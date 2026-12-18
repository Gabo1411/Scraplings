// Cara pintada sin iluminación: muestra la textura tal cual, sin teñirla con las luces de la escena.
// Se usa mientras se pinta, para que cada color se vea como se eligió (el sol y el ambiente cálidos volvían beige al gris).
Shader "Scraplings/FlatPainted"
{
    Properties
    {
        _MainTex ("Textura", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return fixed4(tex2D(_MainTex, i.uv).rgb, 1);
            }
            ENDCG
        }
    }
    Fallback "Legacy Shaders/VertexLit"
}
