namespace ZCity;

/// <summary>
/// Physical world pickup for weapons, medicine, armor, and ammo boxes.
/// Preserves exact ZWeaponItem state (clip, chamber, pool, bloodtype, poisons).
/// Renders meshes on a non-networked (NetworkMode.Never) local SkinnedModelRenderer child so
/// authentic Z-City WorldModelFake/Real/GMA models receive full gunmetal calibration, skin/bodygroups,
/// HideBoneTree, and embedded-arm stripping with zero Material.CreateCopy on networked renderers.
/// </summary>
public sealed partial class ZWorldPickup : Component, Component.ICollisionListener
{
	private static int _preloadedGen = -1;
	private static readonly List<ZWorldPickup> _all = new();
	private static Scene _registryScene;

	public static IReadOnlyList<ZWorldPickup> All => GetAllInScene( Game.ActiveScene );

	public static IReadOnlyList<ZWorldPickup> GetAllInScene( Scene scene )
	{
		EnsureRegistryScene( scene );
		for ( int i = _all.Count - 1; i >= 0; i-- )
		{
			var p = _all[i];
			if ( !p.IsValid() || !p.Active || p.Scene != scene )
				_all.RemoveAt( i );
		}
		return _all;
	}

	private static void EnsureRegistryScene( Scene scene )
	{
		if ( !scene.IsValid() )
		{
			_all.Clear();
			_registryScene = null;
			return;
		}
		if ( _registryScene == scene ) return;
		_all.Clear();
		_registryScene = scene;
		foreach ( var p in scene.GetAllComponents<ZWorldPickup>() )
		{
			if ( p.IsValid() && p.Active )
				_all.Add( p );
		}
	}

	private static readonly string[] WeaponPickupSounds =
	[
		"mount://gmod/sound/arc9_eft_shared/weap_ar_pickup.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_dmr_pickup.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_rifle_pickup.ogg.vsnd"
	];

	private static readonly string[] PouchInSounds =
	[
		"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in1.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in2.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in3.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in4.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in5.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in6.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/generic_mag_pouch_in7.ogg.vsnd"
	];

	private static readonly string[] WeaponImpactSoftSounds =
	[
		"physics/metal/weapon_impact_soft1.wav",
		"physics/metal/weapon_impact_soft2.wav",
		"physics/metal/weapon_impact_soft3.wav"
	];

	private static readonly string[] WeaponImpactHardSounds =
	[
		"physics/metal/weapon_impact_hard1.wav",
		"physics/metal/weapon_impact_hard2.wav",
		"physics/metal/weapon_impact_hard3.wav"
	];

	private static readonly string[] ArmorImpactSounds =
	[
		"physics/body/body_medium_impact_soft1.wav",
		"physics/body/body_medium_impact_soft2.wav",
		"physics/body/body_medium_impact_soft3.wav",
		"physics/body/body_medium_impact_soft4.wav",
		"physics/body/body_medium_impact_soft5.wav",
		"physics/body/body_medium_impact_soft6.wav",
		"physics/body/body_medium_impact_soft7.wav"
	];

	private static readonly string[] AmmoImpactSounds =
	[
		"physics/metal/metal_box_impact_soft1.wav",
		"physics/metal/metal_box_impact_soft2.wav",
		"physics/metal/metal_box_impact_soft3.wav"
	];

	[Sync( SyncFlags.FromHost )] public string Kind { get; set; } = "weapon"; // weapon, armor, ammo
	[Sync( SyncFlags.FromHost )] public string ItemId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string DisplayName { get; set; } = "Item";
	[Sync( SyncFlags.FromHost )] public string ItemJson { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public float Durability { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Vomited { get; set; }
	[Sync( SyncFlags.FromHost )] public int Amount { get; set; } = 1;

	public SkinnedModelRenderer VisualRenderer => _visualMr;

	private GameObject _visualGo;
	private SkinnedModelRenderer _visualMr;
	private float _spawnedAt;
	private float _nextImpactSnd;
	private float _nextDropFireAt;
	private bool _pickedUp;
	private bool _floorAdjusted;
	private bool _laidFlat;
	private bool _bonesHiddenApplied;
	private string _appliedItemId = "";
	private string _loadedModelPath = "";
	private bool _loadedUsedExchange;
	private bool _loadedIsSubstituted;
	private int _appliedMountGen = -1;

	protected override void OnEnabled()
	{
		if ( Scene.IsValid() )
		{
			EnsureRegistryScene( Scene );
			if ( !_all.Contains( this ) )
				_all.Add( this );
		}
	}

	protected override void OnDisabled()
	{
		_all.Remove( this );
	}

	protected override void OnStart()
	{
		_spawnedAt = Time.Now;
		EnsurePickupSoundsPreloaded();
		InitializeVisuals();
	}

	protected override void OnDestroy()
	{
		_all.Remove( this );
		if ( _visualGo.IsValid() ) _visualGo.Destroy();
		_visualGo = null;
		_visualMr = null;
	}

	protected override void OnUpdate()
	{
		// Re-apply if synced ItemId arrived after OnStart, mount index refreshed, or visual child missing on client
		bool hasItem = !string.IsNullOrEmpty( ItemId );
		bool itemChanged = hasItem && !string.Equals( _appliedItemId, ItemId, StringComparison.OrdinalIgnoreCase );
		bool mountRefreshed = _appliedMountGen != ZGModContent.IndexGeneration && ZGModContent.IndexGeneration > 0;
		bool missingVisual = !Application.IsDedicatedServer && !_visualMr.IsValid() && hasItem;

		if ( itemChanged || mountRefreshed || missingVisual )
		{
			EnsurePickupSoundsPreloaded();
			if ( itemChanged || missingVisual )
				ApplyFallbackVisualIfNeeded();
			TryApplyMountedVisual();
		}

		// Retry bone-hiding (HideBone / HiddenBones / MagIndex) once SceneModel initializes on Frame 1
		if ( !_bonesHiddenApplied && !Application.IsDedicatedServer && Kind == "weapon"
			&& _visualMr.IsValid() && _visualMr.Model is not null && _visualMr.SceneModel.IsValid() )
		{
			_bonesHiddenApplied = TryApplyStaticHiddenBones( _visualMr, _loadedModelPath, _loadedUsedExchange, _loadedIsSubstituted );
		}
	}

	private void InitializeVisuals()
	{
		ApplyFallbackVisualIfNeeded();
		TryApplyMountedVisual();
	}

	private SkinnedModelRenderer EnsureVisualRenderer()
	{
		if ( Application.IsDedicatedServer || !IsValid || !GameObject.IsValid() ) return null;
		if ( _visualMr.IsValid() ) return _visualMr;

		GameObject existing = null;
		var children = GameObject.Children;
		for ( int i = 0; i < children.Count; i++ )
		{
			var c = children[i];
			if ( c.IsValid() && c.Name == "VisualChild" ) { existing = c; break; }
		}
		if ( existing.IsValid() )
		{
			_visualGo = existing;
			_visualMr = existing.GetComponent<SkinnedModelRenderer>() ?? existing.AddComponent<SkinnedModelRenderer>();
			_visualMr.UseAnimGraph = false;
			_visualMr.RenderType = ModelRenderer.ShadowRenderType.Off;
			return _visualMr;
		}

		// Local-only visual child (NetworkMode.Never -> isNet == false for FixMissingMaterials / Material.CreateCopy safety!)
		var visGo = new GameObject( true, "VisualChild" )
		{
			Parent = GameObject,
			NetworkMode = NetworkMode.Never,
			LocalPosition = Vector3.Zero,
			LocalRotation = Rotation.Identity,
			LocalScale = Vector3.One
		};
		visGo.Tags.Add( "pickup" );
		var smr = visGo.AddComponent<SkinnedModelRenderer>();
		smr.UseAnimGraph = false;
		smr.RenderType = ModelRenderer.ShadowRenderType.Off;
		_visualGo = visGo;
		_visualMr = smr;
		return smr;
	}

	private static string ResolveAmmoModelPath( string ammoName )
	{
		var def = ZAmmoDatabase.Get( ammoName );
		bool isRocket = (def?.IsExplosive ?? false)
			|| (!string.IsNullOrEmpty( ammoName )
				&& (ammoName.Contains( "rpg", StringComparison.OrdinalIgnoreCase )
					|| ammoName.Contains( "rocket", StringComparison.OrdinalIgnoreCase )));
		if ( isRocket ) return ZModels.AmmoRocket;
		if ( def?.IsBuckshot ?? false ) return ZModels.AmmoShotgun;
		return ZModels.AmmoPistol;
	}

	private void ApplyFallbackVisualIfNeeded()
	{
		if ( string.IsNullOrEmpty( ItemId ) ) return;
		_appliedItemId = ItemId;

		string fallbackPath = null;
		Color tint = Color.White;
		float scale = 1f;
		if ( Kind == "weapon" )
		{
			var def = ZWeaponDatabase.Get( ItemId );
			fallbackPath = def?.WorldModel;
			tint = def?.Tint ?? Color.White;
			scale = Math.Clamp( def?.ModelScale ?? 1f, 0.25f, 1.55f );
		}
		else if ( Kind == "armor" )
		{
			var def = ZArmorDatabase.Get( ItemId );
			fallbackPath = def?.PickupModel;
			tint = def?.Tint ?? Color.White;
			scale = 0.55f;
		}
		else if ( Kind == "ammo" )
		{
			fallbackPath = ResolveAmmoModelPath( ItemId );
			tint = Color.White;
			scale = 1f;
		}

		var mdl = (!string.IsNullOrEmpty( fallbackPath ) ? Model.Load( fallbackPath ) : null) ?? Model.Load( ZModels.Box );
		if ( mdl is null ) return;

		var tb = ComputeVisibleBounds( mdl, excludeHiddenWeaponSlots: false );
		if ( !Application.IsDedicatedServer )
		{
			var mr = EnsureVisualRenderer();
			if ( mr.IsValid() && (mr.Model is null || Kind == "ammo") )
			{
				mr.Model = mdl;
				mr.Tint = tint;
				if ( _visualGo.IsValid() )
				{
					_visualGo.LocalScale = scale;
					_visualGo.LocalRotation = Rotation.Identity;
					_visualGo.LocalPosition = -tb.Center * scale;
				}
			}
		}
		if ( Kind == "ammo" || _appliedMountGen <= 0 )
			FitCollider( GameObject, tb, scale, Kind, ItemId );
	}

	private static void EnsurePickupSoundsPreloaded()
	{
		if ( Application.IsDedicatedServer || !ZGModContent.IsInitialized ) return;
		int gen = ZGModContent.IndexGeneration;
		if ( gen <= 0 || _preloadedGen == gen ) return;
		_preloadedGen = gen;

		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_ammobox.wav.vsnd" );
		ZGModContent.PreloadSound( ZGModAssets.SndDisguise );
		foreach ( var s in WeaponPickupSounds ) ZGModContent.PreloadSound( s );
		foreach ( var s in PouchInSounds ) ZGModContent.PreloadSound( s );
		foreach ( var s in WeaponImpactSoftSounds ) PreloadDual( s );
		foreach ( var s in WeaponImpactHardSounds ) PreloadDual( s );
		foreach ( var s in ArmorImpactSounds ) PreloadDual( s );
		foreach ( var s in AmmoImpactSounds ) PreloadDual( s );
	}

	private static void PreloadDual( string relPath )
	{
		ZGModContent.PreloadSound( $"mount://hl2/sound/{relPath}.vsnd" );
		ZGModContent.PreloadSound( $"mount://gmod/sound/{relPath}.vsnd" );
	}

	private static bool TryPlaySourceSound( string relPath, Vector3 pos, float vol, float pitch, float dist = 1200f )
	{
		return ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{relPath}.vsnd", pos, vol, pitch, dist )
			|| ZGModContent.TryPlayMountedSound( $"mount://hl2/sound/{relPath}.vsnd", pos, vol, pitch, dist );
	}

	private static bool IsHiddenWeaponSlotMaterial( string matName )
	{
		if ( string.IsNullOrEmpty( matName ) ) return false;
		var s = matName.Replace( '\\', '/' );
		int slash = s.LastIndexOf( '/' );
		string baseName = slash >= 0 ? s[(slash + 1)..] : s;
		return baseName.Equals( "sleeves", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "sleeves.", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "hands_color", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/v_hands", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "v_hands", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "/v_hand/", StringComparison.OrdinalIgnoreCase )
			|| baseName.StartsWith( "v_hand_sheet", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "biker_gloves", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "v_item_maglite", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "w_item_maglite", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "sticker_placeholder", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "toolsnodraw", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>
	/// Computes tight bounds for pickups, preferring authored PhysicsBounds/Bounds when a weapon model
	/// contains hidden embedded arm/hand/sleeve/maglite materials so dropped firearms align tightly with their BoxCollider.
	/// </summary>
	private static BBox ComputeVisibleBounds( Model m, bool excludeHiddenWeaponSlots )
	{
		if ( m is null ) return default;
		var fallback = ZGModContent.GetTightVertexBounds( m );
		if ( fallback.Size.LengthSquared < 0.01f ) fallback = m.Bounds;
		if ( !excludeHiddenWeaponSlots ) return fallback;

		try
		{
			var mats = m.Materials;
			if ( mats.IsDefaultOrEmpty ) return fallback;
			bool hasHidden = false;
			for ( int i = 0; i < mats.Length; i++ )
			{
				if ( IsHiddenWeaponSlotMaterial( mats[i]?.Name ) )
				{
					hasHidden = true;
					break;
				}
			}
			if ( !hasHidden ) return fallback;

			// Prefer authored PhysicsBounds (excludes embedded viewmodel arm/sleeve meshes) when tighter than raw vertices
			var pb = m.PhysicsBounds;
			if ( pb.Size.LengthSquared > 4f && pb.Size.LengthSquared < fallback.Size.LengthSquared * 0.9f )
				return pb;

			var mb = m.Bounds;
			if ( mb.Size.LengthSquared > 4f && mb.Size.LengthSquared < fallback.Size.LengthSquared * 0.85f )
				return mb;
		}
		catch { }

		return fallback;
	}

	private static string ResolveWeaponDropPath( string itemId, ZGModWeaponAsset wepAsset, ZWeaponExact wEx, out bool usedExchange, out bool isSubstituted )
	{
		usedExchange = false;
		isSubstituted = false;
		var baseResolved = wepAsset is not null ? ZGModContent.ResolvePath( wepAsset.Model ) : null;

		// 1. Prefer authentic WorldModelExchange for melee/consumable prop weapons (w_hammer, metalPot, bottle, mug, chair_leg, etc.)
		if ( !string.IsNullOrWhiteSpace( wEx?.WorldModelExchange ) )
		{
			var exRel = wEx.WorldModelExchange.Replace( '\\', '/' ).TrimStart( '/' );
			if ( !exRel.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) exRel += ".vmdl";
			var exResolved = ZGModContent.ResolvePath( $"mount://gmod/{exRel}" )
				?? ZGModContent.ResolvePath( $"mount://hl2/{exRel}" )
				?? ZGModContent.ResolvePath( $"mount://css/{exRel}" );
			if ( !string.IsNullOrEmpty( exResolved ) )
			{
				usedExchange = true;
				isSubstituted = string.IsNullOrEmpty( baseResolved )
					|| !string.Equals( exResolved, baseResolved, StringComparison.OrdinalIgnoreCase );
				return exResolved;
			}
		}

		// 2. Never fall back to ancient CS:S w_*.mdl DropModel when an authentic Z-City GMA model exists on wepAsset.Model
		if ( wepAsset is not null
			&& !string.IsNullOrEmpty( wepAsset.DropModel )
			&& wepAsset.DropModel.StartsWith( "mount://css/models/weapons/w_", StringComparison.OrdinalIgnoreCase )
			&& !string.IsNullOrEmpty( wepAsset.Model )
			&& wepAsset.Model.StartsWith( "mount://gmod/", StringComparison.OrdinalIgnoreCase )
			&& !string.IsNullOrEmpty( baseResolved ) )
		{
			isSubstituted = false;
			return baseResolved;
		}

		var mp = ZGModContent.ResolveWeaponDropModelPath( itemId );
		isSubstituted = !string.IsNullOrEmpty( mp )
			&& !string.IsNullOrEmpty( baseResolved )
			&& !string.Equals( mp, baseResolved, StringComparison.OrdinalIgnoreCase );
		return mp;
	}

	private static string StripModelExtForMatch( string p )
	{
		if ( string.IsNullOrEmpty( p ) ) return "";
		p = p.Replace( '\\', '/' ).TrimStart( '/' );
		if ( p.EndsWith( ".vmdl_c", StringComparison.OrdinalIgnoreCase ) ) p = p[..^7];
		else if ( p.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) p = p[..^5];
		if ( p.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase ) ) p = p[..^4];
		return p;
	}

	private static bool MatchesExactFakeModel( string resolvedPath, ZWeaponExact wEx )
	{
		if ( string.IsNullOrEmpty( resolvedPath ) || string.IsNullOrWhiteSpace( wEx?.WorldModelFake ) )
			return false;
		var fakeNorm = StripModelExtForMatch( wEx.WorldModelFake );
		var resNorm = StripModelExtForMatch( resolvedPath );
		return !string.IsNullOrEmpty( fakeNorm ) && resNorm.Contains( fakeNorm, StringComparison.OrdinalIgnoreCase );
	}

	private bool TryApplyStaticHiddenBones( SkinnedModelRenderer smr, string mp, bool usedExchange, bool isSubstituted )
	{
		if ( !smr.IsValid() || smr.Model is null ) return true;
		if ( !smr.SceneModel.IsValid() ) return false; // Retry once SceneModel initializes on next tick

		var wepAsset = ZGModContent.GetWeaponAsset( ItemId );
		if ( !usedExchange && !isSubstituted && !string.IsNullOrEmpty( wepAsset?.HideBone ) )
			ZGModContent.HideBoneTree( smr, wepAsset.HideBone );

		if ( !usedExchange && !isSubstituted && ZWeaponExactData.TryGet( ItemId, out var wEx ) && MatchesExactFakeModel( mp, wEx ) )
		{
			var bank = ZAnimBank.GetForModel( mp );
			void HideExactBone( string boneRef )
			{
				if ( string.IsNullOrWhiteSpace( boneRef ) ) return;
				string targetName = boneRef;
				if ( int.TryParse( boneRef, out int bIdx ) && bank is not null && bIdx >= 0 && bIdx < bank.Bones.Length )
					targetName = bank.Bones[bIdx].Name;

				// Keep RPG warhead visible if the dropped launcher still has a round loaded
				if ( string.Equals( ItemId, "weapon_hg_rebelrpg", StringComparison.OrdinalIgnoreCase )
					&& targetName.Contains( "rocket", StringComparison.OrdinalIgnoreCase ) )
				{
					try
					{
						var wi = Json.Deserialize<ZWeaponItem>( ItemJson );
						if ( wi is not null && wi.Clip > 0 ) return;
					}
					catch { }
				}
				ZGModContent.HideBoneTree( smr, targetName );
			}

			if ( wEx.HiddenBones is { Length: > 0 } hb )
				foreach ( var b in hb ) HideExactBone( b );
			if ( wEx.MagIndex >= 0 )
				HideExactBone( wEx.MagIndex.ToString() );
		}
		return true;
	}

	private void TryApplyMountedVisual()
	{
		if ( string.IsNullOrEmpty( ItemId ) ) return;
		_appliedItemId = ItemId;
		int gen = ZGModContent.IndexGeneration;
		if ( Kind == "ammo" )
		{
			ApplyFallbackVisualIfNeeded();
			if ( gen > 0 ) _appliedMountGen = gen;
			return;
		}
		if ( gen > 0 && _appliedMountGen == gen && (Application.IsDedicatedServer || (_visualMr.IsValid() && _visualMr.Model is not null)) )
			return;
		if ( gen > 0 ) _appliedMountGen = gen;

		var wepAsset = Kind == "weapon" ? ZGModContent.GetWeaponAsset( ItemId ) : null;
		var armAsset = Kind == "armor" ? ZGModContent.GetArmorAsset( ItemId ) : null;
		ZWeaponExact wEx = null;
		if ( Kind == "weapon" ) ZWeaponExactData.TryGet( ItemId, out wEx );

		bool usedExchange = false;
		bool isSubstituted = false;
		string mp = Kind == "weapon" ? ResolveWeaponDropPath( ItemId, wepAsset, wEx, out usedExchange, out isSubstituted )
			: Kind == "armor" ? ZGModContent.ResolveArmorDropModelPath( ItemId )
			: null;
		if ( string.IsNullOrEmpty( mp ) ) return;

		float ComputeScale( Model m, BBox visibleBounds )
		{
			if ( Kind == "weapon" )
			{
				if ( string.Equals( ItemId, "weapon_breachcharge", StringComparison.OrdinalIgnoreCase ) ) return 0.42f;
				if ( string.Equals( ItemId, "weapon_hg_jam", StringComparison.OrdinalIgnoreCase ) ) return 0.40f;
				if ( string.Equals( ItemId, "weapon_matches", StringComparison.OrdinalIgnoreCase ) ) return 1.50f;
				if ( string.Equals( ItemId, "weapon_grapplinghook", StringComparison.OrdinalIgnoreCase ) ) return 0.80f;

				var def = ZWeaponDatabase.Get( ItemId );
				float baseSc = wepAsset?.Scale ?? 1f;
				bool hasExplicitScale = false;
				if ( wEx is not null && wEx.ModelScale > 0.01f && MathF.Abs( wEx.ModelScale - 1f ) > 0.005f )
				{
					// w_eq_pills.mdl is much smaller than Lua's Flare.mdl, so keep 0.8f instead of shrinking to a 1.4u speck
					if ( string.Equals( ItemId, "weapon_traitor_poison_consumable", StringComparison.OrdinalIgnoreCase )
						&& (mp.EndsWith( "w_eq_pills.mdl.vmdl", StringComparison.OrdinalIgnoreCase )
							|| mp.EndsWith( "w_eq_pills.vmdl", StringComparison.OrdinalIgnoreCase )) )
						baseSc = 0.80f;
					else
						baseSc = wEx.ModelScale;
					hasExplicitScale = true;
				}
				else if ( !usedExchange && !isSubstituted && wEx is not null && wEx.FakeScale > 0.01f && MathF.Abs( wEx.FakeScale - 1f ) > 0.005f )
				{
					baseSc = wEx.FakeScale;
					hasExplicitScale = true;
				}

				baseSc = Math.Clamp( baseSc, 0.25f, 1.55f );
				if ( hasExplicitScale
					|| string.Equals( ItemId, "weapon_traitor_suit", StringComparison.OrdinalIgnoreCase ) )
					return baseSc;

				if ( def != null && !def.IsFirearm && def.Category != ZWeaponCategory.Melee )
				{
					var sz = visibleBounds.Size.LengthSquared > 0.01f ? visibleBounds.Size : m.Bounds.Size;
					float maxDim = Math.Max( sz.x, Math.Max( sz.y, sz.z ) );
					if ( maxDim > 14f ) return Math.Clamp( 12f / maxDim, 0.25f, 1f );
				}
				return baseSc;
			}
			return 1f;
		}

		void ApplyLoaded( Model m )
		{
			if ( !IsValid || !GameObject.IsValid() || m is null ) return;
			_loadedModelPath = mp;
			_loadedUsedExchange = usedExchange;
			_loadedIsSubstituted = isSubstituted;

			var tb = ComputeVisibleBounds( m, excludeHiddenWeaponSlots: Kind == "weapon" );
			float scale = ComputeScale( m, tb );

			// Keep root at unit scale so BoxCollider operates in exact world HU; center visual child at collider origin
			WorldScale = Vector3.One;
			FitCollider( GameObject, tb, scale, Kind, ItemId );

			if ( Networking.IsHost )
			{
				// Lay tall/skinny syringes flat so dropped fentanyl/morphine doesn't stand upright like a stick
				if ( !_laidFlat && Kind == "weapon"
					&& (string.Equals( ItemId, "weapon_fentanyl", StringComparison.OrdinalIgnoreCase )
						|| string.Equals( ItemId, "weapon_morphine", StringComparison.OrdinalIgnoreCase )
						|| string.Equals( ItemId, "weapon_traitor_poison1", StringComparison.OrdinalIgnoreCase )) )
				{
					_laidFlat = true;
					WorldRotation = WorldRotation * Rotation.FromPitch( 90f );
				}

				// Keep centered collider bottom cleanly above the floor on spawn (prevents tall vests/rifles sinking)
				if ( !_floorAdjusted && Scene.IsValid() )
				{
					_floorAdjusted = true;
					var col = GetComponent<BoxCollider>();
					float halfH = col.IsValid() ? MathF.Max( col.Scale.z * 0.5f, 2f ) : 3f;
					var downTr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 6f, WorldPosition + Vector3.Down * 24f )
						.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
					if ( downTr.Hit && !downTr.StartedSolid )
					{
						float minZ = downTr.HitPosition.z + halfH + 0.5f;
						if ( WorldPosition.z < minZ )
							WorldPosition = WorldPosition.WithZ( minZ );
					}
				}
			}

			if ( Application.IsDedicatedServer ) return;
			var mr = EnsureVisualRenderer();
			if ( !mr.IsValid() ) return;

			mr.MaterialOverride = null;
			mr.Model = m;
			mr.Tint = Color.White;
			if ( _visualGo.IsValid() )
			{
				_visualGo.LocalScale = scale;
				_visualGo.LocalRotation = Rotation.Identity;
				_visualGo.LocalPosition = -tb.Center * scale;
			}

			if ( Kind == "weapon" )
			{
				if ( wepAsset is not null && !isSubstituted )
				{
					ZGModContent.ApplyWeaponVisuals( mr, wepAsset, applyBodyGroups: true );
				}
				else
				{
					mr.ClearMaterialOverrides();
					ZGModContent.FixMissingMaterials( mr, false, isWeapon: !usedExchange );
				}
				_bonesHiddenApplied = TryApplyStaticHiddenBones( mr, mp, usedExchange, isSubstituted );
			}
			else
			{
				mr.ClearMaterialOverrides();
				ZGModContent.FixMissingMaterials( mr, false, isWeapon: false );
				if ( !string.IsNullOrEmpty( armAsset?.MaterialOverride ) && mr.Materials.Count > 0 )
				{
					var ov = ZGModContent.ResolveMaterial( armAsset.MaterialOverride );
					if ( ov is not null )
					{
						mr.Materials.SetOverride( 0, ov );
						mr.Materials.Apply();
					}
				}
				_bonesHiddenApplied = true;
			}
		}

		var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
		{
			if ( !IsValid || !GameObject.IsValid() ) return;
			ApplyLoaded( loaded );
		}, out bool isMounted );
		if ( isMounted && mdl is not null )
		{
			ApplyLoaded( mdl );
			_appliedMountGen = gen;
		}
	}

	[Rpc.Broadcast]
	private void DropFireFxRpc( string weaponId, bool suppressed, Vector3 pos, Rotation rot, float force, int pellets, string fallbackSound )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Scene.IsValid() )
		{
			ZGModContent.PlayWeaponFireLayered( Scene, weaponId, suppressed, pos, force, pellets, fallbackSound );
			ZBloodSystem.SpawnPrefabFx( Scene, ZModels.FxMuzzleFlash, pos + rot.Forward * 14f, rot, 0.15f, 0.7f );
		}
		else
		{
			ZGModContent.PlayWeaponFire( weaponId, suppressed, pos, fallbackSound );
		}
	}

	private void BroadcastPickupSound( string kind, Vector3 pos )
	{
		// Route through persistent ZGameManager so same-frame GameObject.Destroy() never drops remote RPCs.
		// Armor equip already broadcasts SndDisguise in ZArmorManager.Equip().
		if ( kind == "armor" ) return;
		var gm = ZGameManager.Current;
		if ( !gm.IsValid() ) return;

		if ( kind == "ammo" )
		{
			string snd = ZGModContent.IsGModMounted
				? "mount://gmod/sound/snd_jack_hmcd_ammobox.wav.vsnd"
				: ZSounds.GunFoley;
			gm.BroadcastSound3D( snd, pos, 0.72f, Game.Random.Float( 0.90f, 1.10f ), 1200f );
		}
		else
		{
			string snd = ZGModContent.IsGModMounted
				? Game.Random.FromArray( WeaponPickupSounds )
				: ZSounds.GunFoley;
			gm.BroadcastSound3D( snd, pos, 0.68f, Game.Random.Float( 0.95f, 1.05f ), 1200f );
		}
	}

	[Rpc.Broadcast]
	private void PlayImpactSoundRpc( string kind, Vector3 pos, float speed )
	{
		if ( Application.IsDedicatedServer ) return;
		EnsurePickupSoundsPreloaded();

		float vol = Math.Clamp( (speed - 65f) / 360f, 0.22f, 0.85f );
		float pitch = Game.Random.Float( 0.92f, 1.08f );
		if ( kind == "armor" )
		{
			if ( !TryPlaySourceSound( Game.Random.FromArray( ArmorImpactSounds ), pos, vol * 0.85f, pitch ) )
				ZMath.PlaySound3D( ZSounds.RagdollFall, pos, vol * 0.45f, pitch );
		}
		else if ( kind == "ammo" )
		{
			if ( !TryPlaySourceSound( Game.Random.FromArray( AmmoImpactSounds ), pos, vol * 0.80f, pitch ) )
				ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, vol * 0.40f, pitch );
		}
		else
		{
			var pool = speed >= 240f ? WeaponImpactHardSounds : WeaponImpactSoftSounds;
			if ( !TryPlaySourceSound( Game.Random.FromArray( pool ), pos, vol * 0.85f, pitch ) )
				ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, vol * 0.45f, pitch );
		}
	}


	public void OnCollisionStart( Collision collision )
	{
		Server_OnCollisionStart( collision );
	}

	private static void FitCollider( GameObject go, BBox visibleBounds, float visualScale, string kind, string itemId )
	{
		if ( !go.IsValid() ) return;
		var col = go.GetComponent<BoxCollider>();
		if ( !col.IsValid() ) return;

		var minWorld = new Vector3( 4.5f, 4.5f, 3.5f );
		var maxWorld = new Vector3( 64f, 64f, 42f );
		if ( kind == "weapon" )
		{
			var def = ZWeaponDatabase.Get( itemId );
			if ( string.Equals( itemId, "weapon_kord", StringComparison.OrdinalIgnoreCase )
				|| (!string.IsNullOrEmpty( itemId ) && itemId.StartsWith( "weapon_hg_spear", StringComparison.OrdinalIgnoreCase )) )
			{
				maxWorld = new Vector3( 84f, 84f, 52f );
			}
			else if ( def is { Category: ZWeaponCategory.Pistol or ZWeaponCategory.Revolver } )
			{
				maxWorld = new Vector3( 20f, 20f, 12f );
			}
			else if ( def is { Category: ZWeaponCategory.Grenade or ZWeaponCategory.Medicine or ZWeaponCategory.Consumable }
				&& !string.Equals( itemId, "weapon_traitor_suit", StringComparison.OrdinalIgnoreCase ) )
			{
				maxWorld = new Vector3( 22f, 22f, 16f );
			}
		}
		else if ( kind == "armor" )
		{
			maxWorld = new Vector3( 48f, 48f, 44f );
		}
		else if ( kind == "ammo" )
		{
			maxWorld = new Vector3( 28f, 28f, 20f );
		}

		var scaledSz = visibleBounds.Size * Math.Clamp( visualScale, 0.25f, 1.55f );
		col.Center = Vector3.Zero;
		col.Scale = scaledSz.LengthSquared > 0.01f
			? Vector3.Clamp( scaledSz, minWorld, maxWorld )
			: new Vector3( 8f, 8f, 6f );

		if ( Networking.IsHost )
		{
			var rb = go.GetComponent<Rigidbody>();
			if ( rb.IsValid() ) rb.Sleeping = false;
		}
	}
}
