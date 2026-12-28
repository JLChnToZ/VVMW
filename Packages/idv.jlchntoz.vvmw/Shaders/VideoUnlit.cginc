#include "UnityCG.cginc"
#include "Packages/idv.jlchntoz.vrcw-foundation/Shaders/VRCMirrorCameraSelector.cginc"
#include "./VideoShaderCommon.cginc"

#ifndef VERT_GET_VIDEO_TEXTURE_IMPL
#define VERT_GET_VIDEO_TEXTURE_IMPL vert_getVideoUV
#endif

#ifndef FRAG_GET_VIDEO_TEXTURE_IMPL
#define FRAG_GET_VIDEO_TEXTURE_IMPL frag_getVideoTexture
#endif

#ifndef FRAG_GET_VIDEO_TEXTURE_SS_IMPL
#define FRAG_GET_VIDEO_TEXTURE_SS_IMPL frag_getVideoTextureSuperSample
#endif

DECLARE_VIDEO_TEXTURE(_MainTex)
float4 _Color;
int _IsAVProVideo;
int _ScaleMode;
int _IsMirror;
float4 _StereoShift;
float3 _StereoExtend;
float _AspectRatio;
#ifdef _HAS_EMISSION_INTENSITY
    float _EmissionIntensity;
#endif
#ifdef _ALPHA_CLIP
    float _AlphaClipThreshold;
#endif
#ifdef _ROUND_CORNER
    float _Radius;
#endif

struct appdata {
    float4 vertex : POSITION;
    float2 uv : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct v2f {
    float4 vertex : SV_POSITION;
    #if defined(_ROUND_CORNER) && !defined(_ESTIMATE_ASPECT_RATIO)
        float4 uv : TEXCOORD0;
    #else
        float2 uv : TEXCOORD0;
    #endif
    UNITY_FOG_COORDS(1)
    #ifdef _ESTIMATE_ASPECT_RATIO
        float3 worldPos : TEXCOORD2;
    #endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

#ifdef _ROUND_CORNER
    void clipRoundCorner(float2 uv, float aspectRatio, float radius) {
        uv = (0.5 - abs(uv - 0.5)) * float2(aspectRatio, 1) - radius;
        UNITY_BRANCH if (all(uv < 0)) clip(radius - length(uv));
    }
#endif

v2f vert (appdata v) {
    v2f o;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_INITIALIZE_OUTPUT(v2f, o);
    UNITY_BRANCH if (!isVisibleInVRC()) return o;
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.vertex = UnityObjectToClipPos(v.vertex);
    UNITY_BRANCH if (_IsMirror && isInVRCMirror()) v.uv.x = 1.0 - v.uv.x;
    #ifdef _ESTIMATE_ASPECT_RATIO
        o.uv = v.uv;
        o.worldPos = mul(unity_ObjectToWorld, v.vertex.xyz).xyz;
    #else
        o.uv.xy = VERT_GET_VIDEO_TEXTURE_IMPL(v.uv, _MainTex_TexelSize, _ScaleMode, _AspectRatio, _StereoShift, _StereoExtend);
        #ifdef _ROUND_CORNER
            o.uv.zw = v.uv;
        #endif
    #endif
    UNITY_TRANSFER_FOG(o, o.vertex);
    return o;
}

half4 frag (v2f i) : SV_Target {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    #ifdef _ESTIMATE_ASPECT_RATIO
        float aspectRatio = estimateAspectRatio(i.worldPos, i.uv);
        float2 uv = VERT_GET_VIDEO_TEXTURE_IMPL(i.uv, _MainTex_TexelSize, _ScaleMode, aspectRatio, _StereoShift, _StereoExtend);
    #else
        float aspectRatio = _AspectRatio;
        float2 uv = i.uv.xy;
    #endif
    #ifdef _ROUND_CORNER
        #ifdef _ESTIMATE_ASPECT_RATIO
            float2 uvRound = i.uv;
        #else
            float2 uvRound = i.uv.zw;
        #endif
        clipRoundCorner(uvRound, aspectRatio, _Radius);
    #endif
    #ifdef _SUPER_SAMPLE
        half4 c = FRAG_GET_VIDEO_TEXTURE_SS_IMPL(_MainTex, uv, _MainTex_TexelSize, _IsAVProVideo, _StereoShift, _StereoExtend);
    #else
        half4 c = FRAG_GET_VIDEO_TEXTURE_IMPL(_MainTex, uv, _IsAVProVideo, _StereoShift, _StereoExtend);
    #endif
    #ifdef _HAS_EMISSION_INTENSITY
        c.rgb *= _EmissionIntensity;
    #endif
    #ifdef _ALPHA_CLIP
        clip(c.a - _AlphaClipThreshold);
    #endif
    c *= _Color;
    UNITY_APPLY_FOG(i.fogCoord, c);
    return c;
}