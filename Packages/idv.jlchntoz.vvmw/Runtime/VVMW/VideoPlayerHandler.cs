using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.Base;
using VRC.Udon.Common.Enums;
using JLChnToZ.VRC.Foundation;
using JLChnToZ.VRC.Foundation.I18N;

#if UNITY_EDITOR && !COMPILER_UDONSHARP
using UnityEngine.Rendering;
using UnityEditor;
using VRC.SDK3.Video.Components;
using VRC.SDK3.Video.Components.AVPro;
#endif

namespace JLChnToZ.VRC.VVMW {
    /// <summary>
    /// A backend for loading and displaying videos.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
    [RequireComponent(typeof(BaseVRCVideoPlayer), typeof(Renderer))]
    [DisallowMultipleComponent]
    [AddComponentMenu("VizVid/Components/Video Player Handler")]
    [DefaultExecutionOrder(0)]
    [HelpURL("https://xtlcdn.github.io/VizVid/docs/#builtin-module--avpro-module")]
    public class VideoPlayerHandler : AbstractMediaPlayerHandler {
        string[] realTimeProtocols = new string[] { "rtsp", "rtmp", "rtspt", "rtspu", "rtmps", "rtsps" };
        [SerializeField, LocalizedLabel] string texturePropertyName = "_MainTex";
        [SerializeField, LocalizedLabel] string speedParameterName = "Speed";
        [SerializeField, LocalizedLabel] bool useSharedMaterial = true;
        [SerializeField, LocalizedLabel] AudioSource primaryAudioSource, primaryAudioSourceR;
        [SerializeField, Resolve(nameof(primaryAudioSource), NullOnly = false)] GameObject primaryAudioSourceGO;
        [SerializeField, LocalizedLabel] bool useFlickerWorkaround = true;
        [SerializeField] bool isAvPro;
        [SerializeField, LocalizedLabel] Material blitMaterial;
        [SerializeField, LocalizedLabel] bool isLowLatency;
        [SerializeField] RateLimitResolver rateLimitResolver;
        [SerializeField, Resolve(".")] Animator animator;
        [SerializeField, Resolve(".")] BaseVRCVideoPlayer videoPlayer;
        [SerializeField, Resolve(".")] new Renderer renderer;
        RenderTexture bufferedTexture;
        bool isWaitingForTexture, isReblitRunning, isLoadUrlRequested, isTexturePollScheduled, hasTexture;
        MaterialPropertyBlock propertyBlock;
        int texturePropertyID, speedParameterID;
        bool isRealTimeProtocol;
        bool afterFirstRun;
        bool shouldPollPlaying;
        float playbackSpeed = 1, actualPlaybackSpeed = 1;
        VRCUrl loadedUrl;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override bool IsActive {
            get => isActive;
            set {
                isActive = value;
                if (!isActive) {
                    videoPlayer.Stop();
                    isReady = false;
                }
            }
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override float Time {
            get => videoPlayer.GetTime();
            set {
                videoPlayer.SetTime(value);
                // If it is paused, we need to blit the screen manually.
                if (isPaused) BlitBufferScreen();
            }
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override bool IsAvPro => isAvPro && !Utilities.IsValid(bufferedTexture);

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override float Duration {
            get {
                if (isRealTimeProtocol) return float.PositiveInfinity;
                if (!IsReady) return 0;
                float duration = videoPlayer.GetDuration();
                if (duration > 0 && !float.IsInfinity(duration)) return duration;
                return float.PositiveInfinity;
            }
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override Texture Texture => Utilities.IsValid(texture) && Utilities.IsValid(bufferedTexture) ? bufferedTexture : texture;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override AudioSource PrimaryAudioSource => primaryAudioSource;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override AudioSource PrimaryAudioSourceR => primaryAudioSourceR;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override bool Loop {
            get => videoPlayer.Loop;
            set => videoPlayer.Loop = value;
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override bool IsReady => isReady && videoPlayer.IsReady;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override bool IsPlaying => videoPlayer.IsPlaying;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override bool IsPaused => isPaused;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override bool SupportSpeedAdjustment => animator && !isRealTimeProtocol;

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override float Speed {
            get => SupportSpeedAdjustment ? actualPlaybackSpeed : 1;
            set {
                if (!animator || Mathf.Approximately(playbackSpeed, value)) return;
                playbackSpeed = value;
                SetPlaybackSpeed();
                if (isActive && isAvPro && !isRealTimeProtocol &&
                    !VRCUrl.IsNullOrEmpty(currentUrl))
                    core._RequestReloadUrl();
            }
        }

        void OnEnable() {
            Initialize();
            if (isActive && !VRCUrl.IsNullOrEmpty(currentUrl)) LoadUrl();
        }

        void Initialize() {
            if (afterFirstRun) return;
            afterFirstRun = true;
            texturePropertyID = VRCShader.PropertyToID(texturePropertyName);
            if (Utilities.IsValid(animator)) {
                speedParameterID = Animator.StringToHash(speedParameterName);
                animator.Rebind();
            }
            // This will actually instantiate a material clone,
            // and then the video screen output texture will be assigned to the clone instead of the original material.
            if (useSharedMaterial)
                renderer.sharedMaterial = renderer.material;
        }

        void OnDisable() {
            if (isActive) videoPlayer.Stop();
            shouldPollPlaying = false;
        }

#if COMPILER_UDONSHARP
        public
#endif
        void _GetTexture() {
            isTexturePollScheduled = false;
            if (!isActive || (isWaitingForTexture && !videoPlayer.IsPlaying)) {
                isWaitingForTexture = false;
                ClearTexture();
                return;
            }
            // Keep polling even if AVPro has destroyed the old texture during a resolution change.
            if (!isWaitingForTexture && !hasTexture) return;
            var current = ReadRendererTexture();
            if (Utilities.IsValid(current) && (isWaitingForTexture || current != texture)) {
                if (hasTexture)
                    Debug.Log($"[VVMW] Video texture of {playerName} changed: {current.width}x{current.height}.");
                texture = current;
                isWaitingForTexture = false;
                hasTexture = true;
                if (Utilities.IsValid(bufferedTexture) &&
                    (bufferedTexture.width != texture.width || bufferedTexture.height != texture.height)) {
                    // The running blit loop recreates it at the new size on its next run.
                    Debug.Log($"[VVMW] Released temporary render texture for {playerName}.");
                    VRCRenderTexture.ReleaseTemporary(bufferedTexture);
                    bufferedTexture = null;
                }
                BlitBufferScreen();
                core._OnTextureChanged();
            }
            isTexturePollScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_GetTexture), isWaitingForTexture ? 0.2F : 0.5F);
        }

        Texture ReadRendererTexture() {
            if (useSharedMaterial)
                return renderer.sharedMaterial.GetTexture(texturePropertyID);
            if (!Utilities.IsValid(propertyBlock)) propertyBlock = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(propertyBlock);
            return propertyBlock.GetTexture(texturePropertyID);
        }

        void BlitBufferScreen() {
            if (!(core.enableMipmap || (isAvPro && useFlickerWorkaround && Utilities.IsValid(blitMaterial))) ||
                isReblitRunning || !Utilities.IsValid(texture) || !videoPlayer.IsPlaying)
                return;
            isReblitRunning = true;
            SendCustomEventDelayedFrames(nameof(_BlitBufferScreen), 0, EventTiming.LateUpdate);
            if (Utilities.IsValid(bufferedTexture) && texture.width == bufferedTexture.width && texture.height == bufferedTexture.height)
                return;
            Debug.Log($"[VVMW] Released temporary render texture for {playerName}.");
            VRCRenderTexture.ReleaseTemporary(bufferedTexture);
            bufferedTexture = null;
        }

#if COMPILER_UDONSHARP
        public
#endif
        void _BlitBufferScreen() {
            if (!isActive || !videoPlayer.IsPlaying || !Utilities.IsValid(texture)) {
                isReblitRunning = false;
                return;
            }
            if (isPaused)
                SendCustomEventDelayedSeconds(nameof(_BlitBufferScreen), 0.2F, EventTiming.LateUpdate);
            else
                SendCustomEventDelayedFrames(nameof(_BlitBufferScreen), 0, EventTiming.LateUpdate);
            if (!Utilities.IsValid(bufferedTexture)) {
                int width = texture.width, height = texture.height;
                bool useMipmap = core.enableMipmap;
                Debug.Log($"[VVMW] Created temporary render texture for {playerName}: {width}x{height} {(useMipmap ? "with" : "without")} mipmap.");
                var descriptor = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB64, 0, useMipmap ? -1 : 0, RenderTextureReadWrite.sRGB);
                descriptor.msaaSamples = 1;
                descriptor.useMipMap = useMipmap;
                descriptor.autoGenerateMips = useMipmap;
                bufferedTexture = VRCRenderTexture.GetTemporary(descriptor);
                bufferedTexture.wrapMode = TextureWrapMode.Clamp;
                bufferedTexture.useMipMap = useMipmap;
                bufferedTexture.autoGenerateMips = useMipmap;
                core._OnTextureChanged();
            }
            if (Utilities.IsValid(blitMaterial)) {
                blitMaterial.SetTextureOffset(texturePropertyID, Vector2.zero);
                blitMaterial.SetTextureScale(texturePropertyID, Vector2.one);  
                VRCGraphics.Blit(texture, bufferedTexture, blitMaterial);
            } else
                VRCGraphics.Blit(texture, bufferedTexture);
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override void LoadUrl(VRCUrl url, bool reload) {
            if (videoPlayer.IsPlaying) videoPlayer.Stop();
            if (!isActive) return;
            bool skip = !reload &&
                !VRCUrl.IsNullOrEmpty(currentUrl) &&
                currentUrl.Equals(url) &&
                IsReady;
            if (skip) {
                float duration = videoPlayer.GetDuration();
                skip = duration > 0 && !float.IsInfinity(duration);
            }
            currentUrl = url;
            isRealTimeProtocol = IsRealTimeProtocol(url);
            isPaused = false;
            if (skip) {
                videoPlayer.SetTime(0);
                SendCustomEventDelayedFrames("_onVideoReady", 0);
            } else {
                ClearTexture();
                LoadUrl();
            }
        }

        void LoadUrl() {
            isReady = false;
            SetPlaybackSpeed();
            if (!isLoadUrlRequested) {
                float delay = Utilities.IsValid(rateLimitResolver) ? rateLimitResolver._GetSafeLoadUrlDelay() : 0;
                if (delay > 0) {
                    isLoadUrlRequested = true;
                    SendCustomEventDelayedSeconds(nameof(_DoLoadUrl), delay);
                } else if (isActiveAndEnabled) {
                    loadedUrl = currentUrl;
                    videoPlayer.LoadURL(currentUrl);
                    core._VideoBeginLoad();
                }
            }
        }

#if COMPILER_UDONSHARP
        public
#endif
        void _DoLoadUrl() {
            isLoadUrlRequested = false;
            if (!isActive || VRCUrl.IsNullOrEmpty(currentUrl) || !isActiveAndEnabled)
                return;
            loadedUrl = currentUrl;
            videoPlayer.LoadURL(currentUrl);
            core._VideoBeginLoad();
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override void Play() {
            if (!isActive) return;
            videoPlayer.Play();
            shouldPollPlaying = true;
            OnVideoPlay();
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override void Pause() {
            if (!isActive) return;
            videoPlayer.Pause();
            shouldPollPlaying = false;
            OnVideoPause();
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override void Stop() {
            if (!isActive) return;
            videoPlayer.Stop();
            shouldPollPlaying = false;
            if (isRealTimeProtocol) {
                isRealTimeProtocol = false;
                loadedUrl = currentUrl = VRCUrl.Empty;
            }
            OnVideoEnd();
        }

        public override void OnVideoError(VideoError videoError) {
            if (!isActive) return;
            isReady = false;
            core.OnVideoError(videoError);
        }

        public override void OnVideoReady() {
            actualPlaybackSpeed = playbackSpeed;
            if (VRCUrl.IsNullOrEmpty(currentUrl) || !currentUrl.Equals(loadedUrl)) return;
            UpdatePrimaryAudioSourcePitch();
            isPaused = false;
            isReady = true;
            if (!isActive) {
                videoPlayer.Stop(); // No longer your turn
                return;
            }
            if (!isRealTimeProtocol) {
                float duration = videoPlayer.GetDuration();
                if (duration <= 0 || float.IsInfinity(duration) || float.IsNaN(duration)) {
                    isRealTimeProtocol = true;
                    if (isAvPro && playbackSpeed != 1) {
                        LoadUrl();
                        return;
                    }
                }
            }
            core.OnVideoReady();
        }

        public override void OnVideoStart() {
            isPaused = false;
            if (isActive) core.OnVideoStart();
            if (!isWaitingForTexture) {
                isWaitingForTexture = true;
                // Reuse a pending poll rather than starting a second delayed-event chain.
                if (!isTexturePollScheduled) _GetTexture();
            }
        }

#if COMPILER_UDONSHARP
        public void _onVideoPlay() => OnVideoPlay();
#endif

        public override void OnVideoPlay() {
            if (!videoPlayer.IsPlaying) {
                // Quirks in Quest: sometimes IsPlaying returns false immediately after play is called.
                if (shouldPollPlaying) SendCustomEventDelayedFrames(nameof(OnVideoPlay), 0);
                return;
            }
            isPaused = false;
            shouldPollPlaying = false;
            if (!isActive) return;
            BlitBufferScreen();
            core.OnVideoPlay();
        }

#if COMPILER_UDONSHARP
        public void _onVideoPause() => OnVideoPause();
#endif

        public override void OnVideoPause() {
            isPaused = true;
            shouldPollPlaying = false;
            if (!isActive) return;
            core.OnVideoPause();
        }

        public override void OnVideoEnd() {
            // Here are quirky behaviors of AVPro video player for firing OnVideoEnd event:
            // 1. If it's real-time protocol,
            //    it doesn't mean the stream is ended,
            //    so we have to ignore this event.
            if (isAvPro && isRealTimeProtocol) return;
            // 2. For video has measurable duration,
            //    its IsPlaying flag doesn't change to false even it reaches the end,
            //    so we have to stop it manually.
            if (videoPlayer.IsPlaying) videoPlayer.Stop();
            shouldPollPlaying = false;
            isPaused = false;
            isReady = false;
            if (!isActive) return;
            ClearTexture();
            if (isActiveAndEnabled) core.OnVideoEnd();
        }

        public override void OnVideoLoop() {
            isPaused = false;
            if (!isActive) return;
            core.OnVideoLoop();
        }

        bool IsRealTimeProtocol(VRCUrl url) =>
            TryGetUrl(url, out var urlStr) && IsRealTimeProtocolS(urlStr);

        bool IsRealTimeProtocolS(string urlStr) {
            if (string.IsNullOrEmpty(urlStr) || urlStr.Length < 7) return false;
            int index = urlStr.IndexOf("://");
            if (index < 0 || index > 5) return false;
            var protocol = urlStr.Substring(0, index).ToLower();
            return Array.IndexOf(realTimeProtocols, protocol) >= 0;
        }

        void SetPlaybackSpeed() {
            if (!Utilities.IsValid(animator)) return;
            animator.SetFloat(speedParameterID, isRealTimeProtocol ? 1 : playbackSpeed);
            animator.Update(0);
            if (!isAvPro) {
                actualPlaybackSpeed = playbackSpeed;
                UpdatePrimaryAudioSourcePitch();
            }
        }

        void UpdatePrimaryAudioSourcePitch() {
            if (Utilities.IsValid(primaryAudioSource)) primaryAudioSource.pitch = actualPlaybackSpeed;
            if (Utilities.IsValid(primaryAudioSourceR)) primaryAudioSourceR.pitch = actualPlaybackSpeed;
        }

        void ClearTexture() {
            isWaitingForTexture = false;
            texture = null;
            hasTexture = false;
            if (Utilities.IsValid(bufferedTexture)) {
                Debug.Log($"[VVMW] Released temporary render texture for {playerName}.");
                VRCRenderTexture.ReleaseTemporary(bufferedTexture);
                bufferedTexture = null;
            }
            if (isActive) core._OnTextureChanged();
        }

#if COMPILER_UDONSHARP
        public
#else
        internal protected
#endif
        override int IsSupported(string urlStr) {
            if (!urlStr.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return isAvPro && IsRealTimeProtocolS(urlStr) ? isLowLatency ? 2 : 1 : -1;
            int index = urlStr.IndexOf("://");
            if (index < 0) return -1;
            urlStr = urlStr.Substring(index + 3);
            index = urlStr.IndexOf('/');
            var domain = index < 0 ? urlStr : urlStr.Substring(0, index);
            index = urlStr.IndexOf('#');
            if (index < 0) {
                index = urlStr.IndexOf('?');
                if (index < 0) index = urlStr.Length;
            }
            int domainLength = domain.Length;
            if (domain.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)) {
                if (urlStr.IndexOf("/live", domainLength, index - domainLength, StringComparison.OrdinalIgnoreCase) >= 0)
                    return isAvPro ? isLowLatency ? 2 : 1 : -1;
                return 1;
            }
            if (domain.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase))
                return 0;
            if (domain.EndsWith("twitch.tv", StringComparison.OrdinalIgnoreCase))
                return isAvPro ? 1 : 0;
            if (domain.EndsWith("soundcloud.com", StringComparison.OrdinalIgnoreCase))
                return isAvPro ? 1 : -1;
            index = urlStr.LastIndexOf('.', index - 1);
            if (index < 0) return 0;
            switch (urlStr.Substring(index + 1).ToLower()) {
                case "mp4":
                case "mkv":
                case "webm":
                case "aac":
                case "opus":
                case "mov":
                case "avi":
                case "wav":
                case "wma":
                case "wmv":
                case "ogg":
                    return 1;
                case "fla":
                case "flac":
                case "ac3":
                case "mp3":
                case "m3u8":
                case "mpd":
                case "ism":
                    if (isAvPro) return 1; break;
            }
            return 0;
        }

#if UNITY_EDITOR && !COMPILER_UDONSHARP
        protected override void PreProcess() {
            TrustedUrlTypes urlType = default;
            if (!TryGetComponent(out videoPlayer)) return;
            if (!TryGetComponent(out Renderer renderer)) renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.enabled = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.allowOcclusionWhenDynamic = false;
            using (var videoPlayerSo = new SerializedObject(videoPlayer)) {
                videoPlayerSo.FindProperty("autoPlay").boolValue = false;
                videoPlayerSo.FindProperty("loop").boolValue = false;
                if (videoPlayer is VRCAVProVideoPlayer) {
                    urlType = TrustedUrlTypes.AVProDesktop;
                    isLowLatency = videoPlayerSo.FindProperty("useLowLatency").boolValue;
                    if (!videoPlayer.TryGetComponent(out VRCAVProVideoScreen screen))
                        screen = gameObject.AddComponent<VRCAVProVideoScreen>();
                    using (var screenSo = new SerializedObject(screen)) {
                        screenSo.FindProperty("videoPlayer").objectReferenceValue = videoPlayer;
                        screenSo.FindProperty("materialIndex").intValue = 0;
                        screenSo.FindProperty("textureProperty").stringValue = texturePropertyName;
                        screenSo.FindProperty("useSharedMaterial").boolValue = false;
                        screenSo.ApplyModifiedPropertiesWithoutUndo();
                    }
                    bool hasRight = ApplyAVProSpeaker(primaryAudioSourceR, 2);
                    ApplyAVProSpeaker(primaryAudioSource, hasRight ? 1 : 0);
                } else if (videoPlayer is VRCUnityVideoPlayer) {
                    urlType = TrustedUrlTypes.UnityVideo;
                    videoPlayerSo.FindProperty("renderMode").intValue = 1;
                    videoPlayerSo.FindProperty("targetMaterialRenderer").objectReferenceValue = renderer;
                    videoPlayerSo.FindProperty("targetMaterialProperty").stringValue = texturePropertyName;
                    videoPlayerSo.FindProperty("aspectRatio").intValue = 0;
                    if (Utilities.IsValid(primaryAudioSource)) {
                        var targetAudioSources = videoPlayerSo.FindProperty("targetAudioSources");
                        targetAudioSources.arraySize = 1;
                        targetAudioSources.GetArrayElementAtIndex(0).objectReferenceValue = primaryAudioSource;
                    }
                }
                videoPlayerSo.ApplyModifiedPropertiesWithoutUndo();
            }
            isAvPro = urlType == TrustedUrlTypes.AVProDesktop;
            useSharedMaterial = isAvPro;
            ApplyTrustedUrlRegex(urlType);
        }

        bool ApplyAVProSpeaker(AudioSource audioSource, int channelMode) {
            if (!Utilities.IsValid(audioSource)) return false;
            if (!audioSource.TryGetComponent(out VRCAVProVideoSpeaker speaker))
                speaker = audioSource.gameObject.AddComponent<VRCAVProVideoSpeaker>();
            using (var speakerSo = new SerializedObject(speaker)) {
                speakerSo.FindProperty("videoPlayer").objectReferenceValue = videoPlayer;
                speakerSo.FindProperty("mode").intValue = channelMode;
                speakerSo.ApplyModifiedPropertiesWithoutUndo();
            }
            return true;
        }
#endif
    }
}