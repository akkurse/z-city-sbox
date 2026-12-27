// Z-City True Infinity-Collimated Zero-Parallax Holographic / Red-Dot Lens (cl_optics.lua:286-474).
// Projects reticle along the pixel's eye ray onto the sight's infinity focal plane directly inside the
// 3D glass mesh — naturally masked by the housing geometry with zero stencil passes or 2D HUD drift.
import sbox.surface.v1;

[Translucent, NoDepthWrite, TwoSided, Blend( BlendMode.Alpha ), Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), ShaderFlag( "DoNotCastShadows" )]
public struct ZCityHoloLens : ISurface
{
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState HoloClamp;

	[Srgb] Texture2D HoloTex;
	float4 HoloColor = float4( 1.0, 0.14, 0.08, 1.0 );
	// xyz = sight world forward, w = angular reticle diameter (radians)
	float4 SightForward = float4( 1.0, 0.0, 0.0, 0.032 );
	// xyz = sight world right, w = extra luminance boost
	float4 SightRight = float4( 0.0, -1.0, 0.0, 0.1 );
	// xyz = sight world up, w = active intensity (0/1)
	float4 SightUp = float4( 0.0, 0.0, 1.0, 1.0 );
	// x = hasHoloTex (0/1), y = glass tint opacity, z = dot-only fallback (0=EOTech ring+dot, 1=dot)
	float4 HoloFlags = float4( 0.0, 0.06, 0.0, 0.0 );

	static float FallbackReticle( float2 uv, bool dotOnly )
	{
		float2 p = uv - 0.5;
		float r = length( p );
		float dotA = 1.0 - smoothstep( 0.018, 0.034, r );
		if ( dotOnly ) return dotA;
		float ring = 1.0 - smoothstep( 0.012, 0.026, abs( r - 0.28 ) );
		float ax = abs( p.x );
		float ay = abs( p.y );
		float tickH = ( 1.0 - smoothstep( 0.010, 0.020, ay ) ) * step( 0.21, ax ) * step( ax, 0.36 );
		float tickV = ( 1.0 - smoothstep( 0.010, 0.020, ax ) ) * step( 0.21, ay ) * step( ay, 0.36 );
		return saturate( max( dotA, max( ring * 0.88, max( tickH, tickV ) ) ) );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o = SurfaceOutput.For( i );
		o.Unlit = true;
		o.Specular = false;
		o.ScreenReflections = false;
		o.Fog = false;
		o.Metalness = 0.0;
		o.Roughness = 0.05;

		float glassA = clamp( HoloFlags.y, 0.0, 0.25 );
		float3 glassCol = float3( 0.025, 0.055, 0.075 );

		float3 viewDir = normalize( i.Position - i.Camera );
		float3 fwd = normalize( SightForward.xyz );
		float fwdDot = dot( viewDir, fwd );

		float retA = 0.0;
		float3 retCol = float3( 1.0, 1.0, 1.0 );

		if ( SightUp.w > 0.01 && fwdDot > 0.25 )
		{
			float3 right = normalize( SightRight.xyz );
			float3 up = normalize( SightUp.xyz );
			float2 angOff = float2( dot( viewDir, right ), -dot( viewDir, up ) ) / fwdDot;
			float angScale = max( SightForward.w, 0.006 );
			float2 uv = 0.5 + angOff / angScale;

			if ( uv.x >= 0.0 && uv.x <= 1.0 && uv.y >= 0.0 && uv.y <= 1.0 )
			{
				if ( HoloFlags.x > 0.5 )
				{
					float4 tex = i.SampleLevel( HoloTex, uv, 0.0, HoloClamp );
					// Supports both alpha-masked PNGs and black-background additive EFT reticle sheets
					float peak = max( tex.r, max( tex.g, tex.b ) );
					retA = saturate( tex.a * peak * 1.65 );
					retCol = peak > 0.001 ? saturate( tex.rgb / peak ) : float3( 1.0, 1.0, 1.0 );
				}
				else
				{
					retA = FallbackReticle( uv, HoloFlags.z > 0.5 );
				}
			}
		}

		// Fade softly at extreme oblique angles off the optic bore
		retA *= smoothstep( 0.25, 0.55, fwdDot ) * saturate( SightUp.w );

		float boost = 2.0 + clamp( SightRight.w, 0.0, 4.0 ) * 2.5;
		float3 linearTint = SrgbGammaToLinear( saturate( HoloColor.rgb ) );
		o.Albedo = lerp( glassCol, float3( 0.0, 0.0, 0.0 ), retA );
		o.Emission = retCol * linearTint * boost * retA;
		o.Opacity = saturate( max( glassA, retA ) );
	}
}
