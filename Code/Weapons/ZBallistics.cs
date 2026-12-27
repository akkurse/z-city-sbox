namespace ZCity;

public static partial class ZBallistics
{
	internal static Rotation SafeLookAt( Vector3 forward )
	{
		if ( forward.LengthSquared < 0.000001f ) return Rotation.Identity;
		var n = forward.Normal;
		var up = MathF.Abs( n.z ) > 0.99f ? Vector3.Forward : Vector3.Up;
		return Rotation.LookAt( n, up );
	}

	internal static float GetSurfaceHardness( Surface surf, out string snd, out string fx, out string decal, out bool hardMat, out bool isMetal )
	{
		string n = surf?.ResourceName?.ToLowerInvariant() ?? "";
		hardMat = false;
		isMetal = false;
		if ( n.Contains( "vent" ) || n.Contains( "grate" ) ) { snd = ZSounds.ImpactMetal; fx = ZModels.FxHitMetal; decal = ZModels.FxDecalMetal; hardMat = true; isMetal = true; return 0.9f; }
		if ( n.Contains( "metal" ) || n.Contains( "steel" ) || n.Contains( "iron" ) ) { snd = ZSounds.ImpactMetal; fx = ZModels.FxHitMetal; decal = ZModels.FxDecalMetal; hardMat = true; isMetal = true; return 1.0f; }
		if ( n.Contains( "concrete" ) || n.Contains( "brick" ) || n.Contains( "stone" ) || n.Contains( "rock" ) || n.Contains( "asphalt" ) || n.Contains( "masonry" ) ) { snd = ZSounds.ImpactConcrete; fx = ZModels.FxHitDefault; decal = ZModels.FxDecalDefault; hardMat = true; return 0.9f; }
		if ( n.Contains( "gravel" ) ) { snd = ZSounds.ImpactConcrete; fx = ZModels.FxHitDirt; decal = ZModels.FxDecalDirt; hardMat = true; return 0.9f; }
		if ( n.Contains( "tile" ) || n.Contains( "ceramic" ) ) { snd = ZSounds.ImpactConcrete; fx = ZModels.FxHitCeramic; decal = ZModels.FxDecalCeramic; hardMat = true; return 0.8f; }
		if ( n.Contains( "glass" ) ) { snd = ZSounds.ImpactGlass; fx = ZModels.FxHitGlass; decal = ZModels.FxDecalGlass; return 0.6f; }
		if ( n.Contains( "wood" ) || n.Contains( "foliage" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitWood; decal = ZModels.FxDecalWood; return 0.5f; }
		if ( n.Contains( "flesh" ) ) { snd = ZSounds.ImpactFlesh; fx = ZModels.FxHitFlesh; decal = ZModels.FxDecalFlesh; return 0.5f; }
		if ( n.Contains( "cardboard" ) || n.Contains( "paper" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitCardboard; decal = ZModels.FxDecalCardboard; return 0.3f; }
		if ( n.Contains( "fabric" ) || n.Contains( "carpet" ) || n.Contains( "cloth" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitFabric; decal = ZModels.FxDecalFabric; return 0.3f; }
		if ( n.Contains( "plastic" ) || n.Contains( "rubber" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitPlastic; decal = ZModels.FxDecalPlastic; return 0.3f; }
		if ( n.Contains( "plaster" ) || n.Contains( "drywall" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitPlaster; decal = ZModels.FxDecalPlaster; return 0.3f; }
		if ( n.Contains( "grass" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitDirt; decal = ZModels.FxDecalDirt; return 0.2f; }
		if ( n.Contains( "sand" ) || n.Contains( "snow" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitDirt; decal = ZModels.FxDecalDirt; return 0.1f; }
		if ( n.Contains( "slosh" ) || n.Contains( "water" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitWater; decal = ""; return 0.05f; }
		if ( n.Contains( "mud" ) ) { snd = ZSounds.ImpactWood; fx = ZModels.FxHitDirt; decal = ZModels.FxDecalDirt; return 0.05f; }
		if ( n.Contains( "dirt" ) ) { snd = ZSounds.ImpactConcrete; fx = ZModels.FxHitDirt; decal = ZModels.FxDecalDirt; return 0.9f; }
		snd = ZSounds.ImpactConcrete; fx = ZModels.FxHitDefault; decal = ZModels.FxDecalDefault;
		return 0.5f;
	}
}

public sealed partial class ZPhysBullet : Component
{
	[Sync( SyncFlags.FromHost )] public string ProjectileWeaponId { get; set; } = "";
	private bool _hasVisibleModel;
	private bool _modelApplied;

	private static void ApplySlowVisualModel( GameObject go, ModelRenderer mr, string weaponId )
	{
		if ( !go.IsValid() || !mr.IsValid() ) return;
		mr.RenderType = ModelRenderer.ShadowRenderType.Off;
		string fallback = ZModels.Grenade40mm;
		string mountPath = weaponId switch
		{
			"weapon_ags_30_handheld" => ZGModContent.ResolvePath( "mount://gmod/models/items/ar2_grenade.mdl.vmdl" ),
			"weapon_hg_crossbow" => ZGModContent.ResolvePath( "mount://gmod/models/crossbow_bolt.mdl.vmdl" ),
			"weapon_hg_bow" => ZGModContent.ResolvePath( "mount://gmod/models/z_city/nmrih/items/arrow/ammo_arrow_single.mdl.vmdl" ),
			_ => null
		};
		float mountedScale = weaponId == "weapon_ags_30_handheld" ? 1.15f : 1.0f;
		float fallbackScale = weaponId == "weapon_ags_30_handheld" ? 1.0f : 0.65f;
		var mdl = ZGModContent.GetModelOrFallback( mountPath, fallback, loaded =>
		{
			if ( go.IsValid() && mr.IsValid() && loaded is not null )
			{
				mr.Model = loaded;
				go.WorldScale = mountedScale;
				ZGModContent.FixMissingMaterials( mr );
			}
		}, out bool mounted );
		mr.Model = mdl ?? Model.Load( fallback );
		go.WorldScale = mounted ? mountedScale : fallbackScale;
		if ( mounted ) ZGModContent.FixMissingMaterials( mr );
	}

	protected override void OnStart()
	{
		if ( !_modelApplied && !string.IsNullOrEmpty( ProjectileWeaponId ) )
		{
			var mr = GetComponent<ModelRenderer>();
			if ( mr.IsValid() )
			{
				ApplySlowVisualModel( GameObject, mr, ProjectileWeaponId );
				_hasVisibleModel = true;
				_modelApplied = true;
			}
		}
	}

	protected override void OnFixedUpdate()
	{
		Server_OnFixedUpdate();
	}
}
