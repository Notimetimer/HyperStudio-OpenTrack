Shader "HyperStudio/DesktopUnlit" {
  // 虚拟屏幕专用：完全不受光照、无反射、无阴影，颜色与源桌面像素 1:1
  Properties {
    _MainTex ("Texture", 2D) = "white" {}
    _Color ("Tint", Color) = (1, 1, 1, 1)
  }
  SubShader {
    Tags { "RenderType"="Opaque" "Queue"="Geometry" }
    Cull Off
    Lighting Off
    ZWrite On
    ZTest LEqual

    Pass {
      CGPROGRAM
      #pragma vertex vert
      #pragma fragment frag
      #include "UnityCG.cginc"

      struct appdata {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
      };

      struct v2f {
        float2 uv : TEXCOORD0;
        float4 pos : SV_POSITION;
      };

      sampler2D _MainTex;
      float4 _MainTex_ST;
      fixed4 _Color;

      v2f vert (appdata v) {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = TRANSFORM_TEX(v.uv, _MainTex);
        return o;
      }

      fixed4 frag (v2f i) : SV_Target {
        return tex2D(_MainTex, i.uv) * _Color;
      }
      ENDCG
    }
  }
  Fallback Off
}
