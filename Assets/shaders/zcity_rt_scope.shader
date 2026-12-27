// Z-City Picture-in-Picture Render-Target Scope lens (exact cl_optics.lua:33-274 parity).
// Renders live magnified ScopeRT + SFP/FFP rotated reticle + 3-layer parallax eye-box vignette.
// When inactive (hipfire / 3P), renders coated dark smoked objective glass.
import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), TwoSided, ShaderFlag( "DoNotCastShadows" )]
public struct ZCityRtScope : ISurface
{
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState ScopeClamp;

	Texture2D ScopeRT;
	[Srgb] Texture2D ReticleTex;
	Texture2D ScopeVignette;

	// x = reticle scale in UV (diameter fraction), y = reticle rotation (rad), z = active (0/1), w = blackout (0/1)
	float4 ScopeParams = float4( 1.0, 0.0, 0.0, 0.0 );
	// xy = layer-1 mirrored eye-box offset (UV), zw = layer-3 off-axis eye-box offset (UV)
	float4 EyeRelief = float4( 0.0, 0.0, 0.0, 0.0 );
	// xy = projected aimWay reticle center offset (UV), z = hasReticleTex (0/1), w = hasVignetteTex (0/1)
	float4 ReticleOffset = float4( 0.0, 0.0, 0.0, 0.0 );
	// x = applySrgbToLinear on RT (0/1), y = black vignette scale, z = gray vignette scale, w = vignette strength
	float4 ScopeExtra = float4( 1.0, 1.0, 1.0, 1.0 );

	static float4 SampleVignetteLayer( SurfaceInput i, MaterialTexture2D vigTex, SamplerState samp, bool hasTex, float2 centeredUv, float2 offsetUv, float scale )
	{
		float invScale = 1.0 / max( scale, 0.1 );
		float2 p = centeredUv - offsetUv;
		if ( hasTex )
		{
			// decals/scope.png is a transparent center surrounded by opaque black shadow
			float2 uv = p * invScale + 0.5;
			if ( uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 )
				return float4( 0.0, 0.0, 0.0, 1.0 );
			return i.SampleLevel( vigTex, uv, 0.0, samp );
		}
		float dist = length( p ) * invScale;
		float a = smoothstep( 0.40, 0.495, dist );
		return float4( 0.0, 0.0, 0.0, a );
	}

	static float4 FallbackMilDotReticle( float2 rc )
	{
		float ax = abs( rc.x );
		float ay = abs( rc.y );
		float r = length( rc );
		float thin = 0.0022;
		float thick = 0.0068;
		float hThin = 1.0 - smoothstep( thin * 0.5, thin, ay );
		float vThin = 1.0 - smoothstep( thin * 0.5, thin, ax );
		float hThick = ( 1.0 - smoothstep( thick * 0.5, thick, ay ) ) * step( 0.22, ax );
		float vThick = ( 1.0 - smoothstep( thick * 0.5, thick, ax ) ) * step( 0.22, ay );
		// Stadia ticks every 0.045 UV
		float tx = abs( frac( ax / 0.045 + 0.5 ) - 0.5 ) * 0.045;
		float ty = abs( frac( ay / 0.045 + 0.5 ) - 0.5 ) * 0.045;
		float hTick = ( 1.0 - smoothstep( 0.0012, 0.0022, tx ) ) * step( ay, 0.008 ) * step( 0.02, ax ) * step( ax, 0.22 );
		float vTick = ( 1.0 - smoothstep( 0.0012, 0.0022, ty ) ) * step( ax, 0.008 ) * step( 0.02, ay ) * step( ay, 0.22 );
		float dotA = 1.0 - smoothstep( 0.003, 0.0055, r );
		float lineA = saturate( max( max( hThin, vThin ), max( max( hThick, vThick ), max( hTick, vTick ) ) ) ) * step( r, 0.495 );
		float3 col = lerp( float3( 0.01, 0.01, 0.01 ), float3( 0.85, 0.06, 0.04 ), dotA * 0.85 );
		return float4( col, saturate( max( lineA, dotA ) ) );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o = SurfaceOutput.For( i );
		o.Unlit = true;
		o.Specular = false;
		o.ScreenReflections = false;
		o.Fog = false;
		o.Metalness = 0.0;
		o.Roughness = 0.08;
		o.Opacity = 1.0;

		float2 uv = i.Uv;
		float2 centered = uv - 0.5;
		float r = length( centered );

		if ( ScopeParams.z < 0.5 )
		{
			// Inactive scope: dark multi-coated Fresnel optic glass
			float ndv = saturate( abs( dot( normalize( i.Normal ), normalize( i.View ) ) ) );
			float fres = pow( 1.0 - ndv, 3.0 );
			float3 tint = lerp( float3( 0.008, 0.014, 0.020 ), float3( 0.06, 0.14, 0.13 ), fres );
			float ring = 1.0 - smoothstep( 0.45, 0.495, r );
			o.Albedo = tint * ring;
			o.Emission = 0.0;
			return;
		}

		if ( ScopeParams.w > 0.5 || r > 0.498 )
		{
			o.Albedo = float3( 0.002, 0.002, 0.003 );
			o.Emission = 0.0;
			return;
		}

		// Live PiP render target sample
		float3 col = i.SampleLevel( ScopeRT, saturate( uv ), 0.0, ScopeClamp ).rgb;
		if ( ScopeExtra.x > 0.5 )
			col = SrgbGammaToLinear( saturate( col ) );

		// Rotated & scaled SFP/FFP reticle at projected aimWay
		float2 rc = centered - ReticleOffset.xy;
		float s, c;
		sincos( ScopeParams.y, s, c );
		// Inverse rotation of sample UV so +ScopeParams.y rotates reticle CCW (matching GMod DrawTexturedRectRotated)
		float2 rotRc = float2( rc.x * c + rc.y * s, -rc.x * s + rc.y * c );
		float retScale = max( ScopeParams.x, 0.05 );
		float2 ruv = rotRc / retScale + 0.5;
		if ( ReticleOffset.z > 0.5 )
		{
			if ( ruv.x >= 0.0 && ruv.x <= 1.0 && ruv.y >= 0.0 && ruv.y <= 1.0 )
			{
				float4 ret = i.SampleLevel( ReticleTex, ruv, 0.0, ScopeClamp );
				col = lerp( col, ret.rgb, saturate( ret.a ) );
			}
		}
		else
		{
			float4 fb = FallbackMilDotReticle( rotRc / clamp( retScale, 0.35, 1.8 ) );
			col = lerp( col, fb.rgb, fb.a );
		}

		// 3-layer eye-box vignette (cl_optics.lua:225-244)
		bool hasVig = ReticleOffset.w > 0.5;
		float vigStr = saturate( ScopeExtra.w );

		// Layer 1: gray (100/255) mirrored tube reflection
		float4 v1 = SampleVignetteLayer( i, ScopeVignette, ScopeClamp, hasVig, centered, EyeRelief.xy, max( ScopeExtra.z, 0.5 ) );
		col = lerp( col, float3( 0.12, 0.12, 0.13 ), v1.a * vigStr * 0.65 );

		// Layer 2: black subtle breathing wobble ring
		float2 wob = float2( atan( radians( cos( i.Time ) ) ), atan( radians( sin( i.Time ) ) ) ) * 0.08;
		float4 v2 = SampleVignetteLayer( i, ScopeVignette, ScopeClamp, hasVig, centered, wob, max( ScopeExtra.y, 0.35 ) );
		col = lerp( col, float3( 0.002, 0.002, 0.002 ), v2.a * vigStr );

		// Layer 3: black off-axis parallax eye-box shadow
		float4 v3 = SampleVignetteLayer( i, ScopeVignette, ScopeClamp, hasVig, centered, EyeRelief.zw, max( ScopeExtra.y, 0.35 ) );
		col = lerp( col, float3( 0.001, 0.001, 0.001 ), v3.a * vigStr );

		// Soft circular tube rim
		float rim = 1.0 - smoothstep( 0.465, 0.498, r );
		o.Albedo = col * rim;
		o.Emission = 0.0;
	}
}
