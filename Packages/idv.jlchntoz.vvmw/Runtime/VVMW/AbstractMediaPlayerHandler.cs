using System;
#if UNITY_EDITOR && !COMPILER_UDONSHARP
using System.Text;
#endif
using System.Text.RegularExpressions;
using UnityEngine;
using VRC.SDKBase;
using JLChnToZ.VRC.Foundation;
using JLChnToZ.VRC.Foundation.I18N;

namespace JLChnToZ.VRC.VVMW {
    /// <summary>
    /// The base class for video player backends.
    /// </summary>
    public abstract partial class AbstractMediaPlayerHandler : VizVidBehaviour {
#if COMPILER_UDONSHARP
        [NonSerialized] public
#else
        internal protected
#endif
        Core core;
#if COMPILER_UDONSHARP
        public
#else
        [LocalizedLabel, SerializeField]
        internal protected
#endif
        string playerName = "";
        protected bool isActive, isReady, isPaused;
        protected Texture texture;
        protected VRCUrl currentUrl;
        [HideInInspector, SerializeField] protected string trustedUrlRegexPattern = "";
        Regex trustedUrlRegex;
        [LocalizedLabel]
#if COMPILER_UDONSHARP
        public
#else
        [SerializeField] internal
#endif
        AbstractMediaPlayerHandler fallbackHandler;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool IsActive { get => isActive; set => isActive = value; }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool IsReady => isReady;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool IsPlaying => false;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool IsPaused => isPaused;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool SupportSpeedAdjustment => false;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual AudioSource PrimaryAudioSource => null;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual AudioSource PrimaryAudioSourceR => PrimaryAudioSource;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual float Time { get => 0; set { } }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual float Speed { get => 1; set { } }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool Loop { get => false; set { } }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool IsAvPro => false;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual float Duration => float.PositiveInfinity;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual Texture Texture => texture;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual bool IsStatic => false;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        abstract void LoadUrl(VRCUrl url, bool reload);

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual void Play() { }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual void Pause() { }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual void Stop() { }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        bool IsCurrentUrlTrusted() {
            if (VRCUrl.IsNullOrEmpty(currentUrl) || string.IsNullOrEmpty(trustedUrlRegexPattern)) return false;
            if (trustedUrlRegex == null) trustedUrlRegex = new Regex(trustedUrlRegexPattern, RegexOptions.Compiled | RegexOptions.IgnoreCase);
            return trustedUrlRegex.IsMatch(currentUrl.Get());
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        virtual int IsSupported(string urlStr) => 0;

        protected virtual bool TryGetUrl(VRCUrl url, out string urlStr) {
            if (VRCUrl.IsNullOrEmpty(url)) {
                urlStr = null;
                return false;
            }
            urlStr = url.Get();
            return true;
        }
    }

#if UNITY_EDITOR && !COMPILER_UDONSHARP
    public abstract partial class AbstractMediaPlayerHandler : ISelfPreProcess, IVizVidCompoonent {
        internal static ApplyTurstedUrl applyTurstedUrl; // Actual method is in TrustedUrlUtls

        Core IVizVidCompoonent.Core => core;

        int IPrioritizedPreProcessor.Priority => -10;

        void ISelfPreProcess.PreProcess() => PreProcess();

        protected virtual void PreProcess() { }

        protected void ApplyTrustedUrlRegex(TrustedUrlTypes urlType) {
            if (!Utilities.IsValid(applyTurstedUrl)) return;
            string[] trustedUrlDomains = null;
            applyTurstedUrl(urlType, ref trustedUrlDomains);
            if (trustedUrlDomains == null || trustedUrlDomains.Length == 0) {
                trustedUrlRegexPattern = "";
                trustedUrlRegex = null;
                return;
            }
            var pattern = new StringBuilder(@"(?i)^[a-z][a-z0-9+.-]*://(?:");
            var exactDomains = new StringBuilder();
            var wildcardDomains = new StringBuilder();
            bool hasExactDomain = false, hasWildcardDomain = false;
            foreach (var domain in trustedUrlDomains) {
                if (string.IsNullOrWhiteSpace(domain)) continue;
                var normalizedDomain = domain.Trim().TrimEnd('.');
                bool allowSubdomains = normalizedDomain.StartsWith("*.", StringComparison.Ordinal);
                if (allowSubdomains) normalizedDomain = normalizedDomain.Substring(2);
                if (string.IsNullOrEmpty(normalizedDomain)) continue;
                var domains = allowSubdomains ? wildcardDomains : exactDomains;
                bool hasPreviousDomain = allowSubdomains ? hasWildcardDomain : hasExactDomain;
                if (hasPreviousDomain) domains.Append('|');
                domains.Append(Regex.Escape(normalizedDomain));
                if (allowSubdomains) hasWildcardDomain = true;
                else hasExactDomain = true;
            }
            if (hasExactDomain) pattern.Append("(?:").Append(exactDomains).Append(')');
            if (hasWildcardDomain) {
                if (hasExactDomain) pattern.Append('|');
                pattern.Append(@"(?:[^/?#:@]+\.)*(?:").Append(wildcardDomains).Append(')');
            }
            trustedUrlRegexPattern = hasExactDomain || hasWildcardDomain ?
                pattern.Append(@")(?::\d+)?(?:[/?#]|$)").ToString() : "";
            trustedUrlRegex = null;
        }
    }

    internal delegate void ApplyTurstedUrl(TrustedUrlTypes type, ref string[] trustedUrlDomains);
#endif
}