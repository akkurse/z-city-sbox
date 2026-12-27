using Sandbox.Physics;

namespace ZCity;

public sealed class ZLootItem
{
	public string Kind { get; set; } // "weapon", "armor", "ammo"
	public string Id { get; set; }
	public string DisplayName { get; set; }
	public int Amount { get; set; }
	public int Clip { get; set; }
	public bool Chambered { get; set; }
	public float Durability { get; set; }
	public float MedPool { get; set; }
	public ZBloodType BloodBagType { get; set; }
	public bool Vomited { get; set; }
	public string ItemJson { get; set; }
}

/// <summary>
/// Hooks into s&amp;box Stage.UpdateBones at order -9 (strictly BEFORE SceneAnimationSystem at order 0)
/// so corpse headgib/amputation/1P-death-cam SetBoneOverride poses upload on the exact same frame
/// with zero 1-frame head flash or neck stretching.
/// </summary>
internal sealed class ZCorpseBoneStageSystem : GameObjectSystem<ZCorpseBoneStageSystem>
{
	public ZCorpseBoneStageSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, -9, OnPreUpdateBones, "ZCity.CorpsePreUpdateBones" );
	}

	private void OnPreUpdateBones()
	{
		if ( !Scene.IsValid() || Scene.IsEditor ) return;
		var corpses = ZCorpse.GetAllInScene( Scene );
		for ( int i = 0; i < corpses.Count; i++ )
		{
			var corpse = corpses[i];
			if ( !corpse.IsValid() || !corpse.Active ) continue;
			try
			{
				corpse.ApplyVisualBoneOverrides();
			}
			catch { }
		}
	}
}

/// <summary>
/// Attached to each corpse physics bone GameObject (Host) to forward collisions into ZCorpse
/// for throttled broadcast FallFoley &amp; body/limb impact thud sounds.
/// </summary>
internal sealed class ZCorpseImpactRelay : Component, Component.ICollisionListener
{
	public ZCorpse OwnerCorpse;

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !OwnerCorpse.IsValid() ) return;
		OwnerCorpse.HandleBodyCollision( collision );
	}
}

/// <summary>
/// Persistent physical ragdoll corpse preserving forensic organism data, lootable inventory,
/// worn armor &amp; bonemerged/prop accessories, full citizen appearance (for remote clients &amp;
/// Infiltrator disguise exchange), exact ValveBiped masses, headboom.mdl gib stump, continuous
/// neck &amp; severed-limb arterial fountains, 1P death camera support, and rigor mortis death spasms.
/// </summary>
public sealed partial class ZCorpse : Component, Component.IDamageable
{
	private static readonly List<ZCorpse> AllCorpses = new();
	private static readonly List<ZCorpse> _registry = new();
	private static Scene _registryScene;
	private const int MaxCorpses = 24;

	public static IReadOnlyList<ZCorpse> All => GetAllInScene( Game.ActiveScene );

	public static IReadOnlyList<ZCorpse> GetAllInScene( Scene scene )
	{
		EnsureRegistryScene( scene );
		for ( int i = _registry.Count - 1; i >= 0; i-- )
		{
			var c = _registry[i];
			if ( !c.IsValid() || !c.Active || c.Scene != scene )
				_registry.RemoveAt( i );
		}
		return _registry;
	}

	private static void EnsureRegistryScene( Scene scene )
	{
		if ( !scene.IsValid() )
		{
			_registry.Clear();
			_registryScene = null;
			return;
		}
		if ( _registryScene == scene ) return;
		_registry.Clear();
		_registryScene = scene;
		foreach ( var c in scene.GetAllComponents<ZCorpse>() )
		{
			if ( c.IsValid() && c.Active )
				_registry.Add( c );
		}
	}
	private static readonly int[] Helmet2Skins = [ 0, 1, 3, 7, 10, 11, 14 ];
	private static readonly string[] BandageBgNames =
	[
		"Chest", "belly", "groin",
		"HandUpLeft", "HandDownLeft", "HandLeft",
		"HandUpRight", "HandDownRight", "HandRight",
		"LegUpLeft", "LegDownLeft",
		"LegUpRught", "LegDownRught"
	];

	private static readonly (string Bone, Vector3 Pos, Angles Ang, float Scale)[] TourniquetSlots =
	[
		("ValveBiped.Bip01_Neck1",      new Vector3( 0, -1.5f, -2f ), new Angles( 90, 90, 90 ), 0.8f),
		("ValveBiped.Bip01_L_UpperArm", new Vector3( 5, -0.5f, -3.2f ), new Angles( 90, 90, 90 ), 0.9f),
		("ValveBiped.Bip01_R_UpperArm", new Vector3( 7, -0.1f, -1.5f ), new Angles( 90, 90, 90 ), 0.9f),
		("ValveBiped.Bip01_L_Thigh",    new Vector3( 13, 0, -4.2f ), new Angles( 90, -90, 90 ), 1.4f),
		("ValveBiped.Bip01_R_Thigh",    new Vector3( 13, -0.3f, -2.6f ), new Angles( 90, -90, 90 ), 1.2f),
	];

	private static readonly string[] FleshHardImpacts =
	[
		"physics/flesh/flesh_impact_hard1.wav",
		"physics/flesh/flesh_impact_hard2.wav",
		"physics/flesh/flesh_impact_hard3.wav",
		"physics/flesh/flesh_impact_hard4.wav",
		"physics/flesh/flesh_impact_hard5.wav",
		"physics/flesh/flesh_impact_hard6.wav"
	];

	private static readonly string[] BodySoftImpacts =
	[
		"physics/body/body_medium_impact_soft1.wav",
		"physics/body/body_medium_impact_soft2.wav",
		"physics/body/body_medium_impact_soft3.wav",
		"physics/body/body_medium_impact_soft4.wav",
		"physics/body/body_medium_impact_soft5.wav",
		"physics/body/body_medium_impact_soft6.wav",
		"physics/body/body_medium_impact_soft7.wav"
	];

	private static readonly string[] BodyHardImpacts =
	[
		"physics/body/body_medium_impact_hard1.wav",
		"physics/body/body_medium_impact_hard2.wav",
		"physics/body/body_medium_impact_hard3.wav",
		"physics/body/body_medium_impact_hard4.wav",
		"physics/body/body_medium_impact_hard5.wav",
		"physics/body/body_medium_impact_hard6.wav"
	];

	[Sync( SyncFlags.FromHost )] public string RpName { get; set; } = "Unknown";
	[Sync( SyncFlags.FromHost )] public string ForensicReport { get; set; } = "No pulse.";
	[Sync( SyncFlags.FromHost )] public string DeathCause { get; set; } = "Unknown";
	[Sync( SyncFlags.FromHost )] public bool HeadExploded { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IdentityHidden { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HasInbuiltIdentityMask { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HasLoot { get; set; }
	[Sync( SyncFlags.FromHost )] public float DeathTime { get; set; }
	[Sync( SyncFlags.FromHost )] public string OutfitId { get; set; } = "civ_hoodie";
	[Sync( SyncFlags.FromHost )] public bool IsValveModel { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsFemale { get; set; }
	[Sync( SyncFlags.FromHost )] public string CitizenModelKey { get; set; } = "Male 07";
	[Sync( SyncFlags.FromHost )] public string JacketKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string PantsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string BootsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public int FacemapIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public int GloveIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public string HatAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string FaceAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string BodyAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public Color PlayerColor { get; set; } = Color.White;
	[Sync( SyncFlags.FromHost )] public string WornArmorCsv { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public ZPlayerClassId PlayerClass { get; set; }
	[Sync( SyncFlags.FromHost )] public int SlugcatVariant { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Disguised { get; set; }
	[Sync( SyncFlags.FromHost )] public int AppearanceRevision { get; set; }
	[Sync( SyncFlags.FromHost )] public bool AmpLArm { get; set; }
	[Sync( SyncFlags.FromHost )] public bool AmpRArm { get; set; }
	[Sync( SyncFlags.FromHost )] public bool AmpLLeg { get; set; }
	[Sync( SyncFlags.FromHost )] public bool AmpRLeg { get; set; }
	[Sync( SyncFlags.FromHost )] public int TourniquetMask { get; set; }
	[Sync( SyncFlags.FromHost )] public int BandagedMask { get; set; }
	[Sync( SyncFlags.FromHost )] public ZTeam Team { get; set; } = ZTeam.Innocent;
	[Sync( SyncFlags.FromHost )] public bool HasTeamBand { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Handcuffed { get; set; }
	[Sync( SyncFlags.FromHost )] public int SkinSeed { get; set; }
	[Sync( SyncFlags.FromHost )] public int BulletWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public int StabWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public int SlashWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public int Bruises { get; set; }
	[Sync( SyncFlags.FromHost )] public int Burns { get; set; }
	[Sync( SyncFlags.FromHost )] public int ExplosionWounds { get; set; }
	[Sync( SyncFlags.FromHost )] public float Blood { get; set; } = 3500f;
	[Sync( SyncFlags.FromHost )] public float Bleed { get; set; }
	[Sync( SyncFlags.FromHost )] public bool CantCheckPulse { get; set; }
	[Sync( SyncFlags.FromHost )] public float FountainPulse { get; set; }
	public bool IsPhysicsFrozen => false;

	/// <summary>
	/// Client-local flag set by ZSpectator during FirstPersonDeath viewing so head &amp; head gear
	/// collapse cleanly in Stage.UpdateBones(-9) without stretching neck skin or clipping the camera.
	/// </summary>
	public bool LocalFirstPersonDeathView { get; set; }

	public List<ZLootItem> Loot { get; } = new();
	public ModelPhysics Physics { get; set; }
	public SkinnedModelRenderer Renderer { get; set; }

	private sealed class CorpseArmorProp
	{
		public GameObject Go;
		public SkinnedModelRenderer Smr;
		public ModelRenderer Mr;
		public string ArmorId;
		public ZArmorSlot Slot;
		public ZPlayer.ZArmorFit Fit;
		public bool IsBoneMerge;
	}

	private GameObject _headStumpGo;
	private GameObject _cuffPropGo;
	private readonly List<(GameObject Go, string Bone, Vector3 Pos, Angles Ang, float Scale)> _limbStumps = new();
	private readonly List<(GameObject Go, string Bone, Vector3 Pos, Angles Ang, float Scale)> _tourniquetProps = new();
	private readonly List<(GameObject Go, ZAccessoryDef Def, bool IsBoneMerge, SkinnedModelRenderer Smr, ModelRenderer Mr)> _accessoryProps = new();
	private readonly List<CorpseArmorProp> _armorProps = new();
	private readonly List<SkinnedModelRenderer> _clonedBoneMergeOverlays = new();
	private PhysicsJoint _neckJoint;
	private float _spasmUntil;
	private float _nextSpasm;
	private float _nextDrip;
	private float _nextClientDrip;
	private float _nextFountain;
	private float _nextLimbFountain;
	private float _nextFallFoley;
	private float _nextBodyThud;
	private float _postMortemHeadDmg;
	private int _appliedAppearanceRev;
	private int _appliedGModGen = -1;
	private bool _appliedIsValve;
	private string _appliedCitizenKey;
	private string _appliedJacketKey;
	private string _appliedPantsKey;
	private string _appliedBootsKey;
	private int _appliedFacemap = -1;
	private int _appliedGloves = -1;
	private ZPlayerClassId _appliedPlayerClass = (ZPlayerClassId)(-1);
	private int _appliedSlugVar = -1;
	private bool _appliedDisguised;
	private string _appliedHatAcc;
	private string _appliedFaceAcc;
	private string _appliedBodyAcc;
	private int _appliedBandagedMask = -1;
	private int _appliedTourniquetMask = -1;
	private int _appliedAmpMask = -1;
	private bool _appliedHandcuffed;
	private Color _appliedPlayerColor;
	private Model _appliedRendererModel;
	private bool _materialsApplied;
	private int _matRetryCount;
	private float _nextMatRetryAt;
	private bool _fallbackModelRequested;
	private string _appliedWornArmorCsv = "";
	private bool _wasHeadExploded;
	private bool _attachmentsBuilt;
	private bool _hadDeathHeadHidden;
	private Model _cachedEyesModel;
	private bool _hasEyesLocal;
	private Transform _headToEyesLocal;


	[Rpc.Broadcast]
	private void PlayImpactAudioRpc( Vector3 pos, bool isHeavyWorld, float speed )
	{
		if ( Application.IsDedicatedServer || !ZFakeRagdoll.IsFinite( pos ) ) return;
		if ( isHeavyWorld )
		{
			ZGModContent.PlayRandomMountedSound( ZGModAssets.FallFoley, pos, 0.75f, Game.Random.Float( 0.95f, 1.15f ) );
			if ( Game.Random.Int( 1, 3 ) == 1 )
				PlayGmodOrHl2Sound( Game.Random.FromArray( FleshHardImpacts ), pos, 0.55f, Game.Random.Float( 0.85f, 1.05f ) );
		}
		else
		{
			float vol = Math.Clamp( (speed - 100f) / 300f, 0.2f, 0.82f );
			var pool = speed >= 260f ? BodyHardImpacts : BodySoftImpacts;
			PlayGmodOrHl2Sound( Game.Random.FromArray( pool ), pos, vol, Game.Random.Float( 0.92f, 1.08f ) );
		}
	}

	private static void PlayGmodOrHl2Sound( string relPath, Vector3 pos, float vol, float pitch )
	{
		if ( string.IsNullOrEmpty( relPath ) ) return;
		if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{relPath}.vsnd", pos, vol, pitch ) )
			ZGModContent.TryPlayMountedSound( $"mount://hl2/sound/{relPath}.vsnd", pos, vol, pitch );
	}

	private bool AnyWornArmorHidesIdentity()
	{
		if ( string.IsNullOrWhiteSpace( WornArmorCsv ) ) return false;
		foreach ( var raw in WornArmorCsv.Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
		{
			var def = ZArmorDatabase.Get( raw.Trim() );
			if ( def is { HidesIdentity: true } ) return true;
		}
		return false;
	}

	/// <summary>Removes a looted or popped armor piece's visual prop from the corpse across all clients and updates face-identity concealment.</summary>
	public void RemoveWornArmorVisual( string armorId )
	{
		if ( string.IsNullOrEmpty( armorId ) ) return;
		if ( Networking.IsHost && !string.IsNullOrEmpty( WornArmorCsv ) )
		{
			var parts = WornArmorCsv.Split( ',', StringSplitOptions.RemoveEmptyEntries ).ToList();
			int idx = parts.FindIndex( p => string.Equals( p.Trim(), armorId, StringComparison.OrdinalIgnoreCase ) );
			if ( idx >= 0 )
			{
				parts.RemoveAt( idx );
				WornArmorCsv = string.Join( ",", parts );
			}
			_appliedWornArmorCsv = WornArmorCsv ?? "";
			IdentityHidden = HeadExploded || HasInbuiltIdentityMask || AnyWornArmorHidesIdentity();
		}
		bool removedProp = false;
		for ( int i = _armorProps.Count - 1; i >= 0; i-- )
		{
			if ( string.Equals( _armorProps[i].ArmorId, armorId, StringComparison.OrdinalIgnoreCase ) )
			{
				if ( _armorProps[i].Go.IsValid() ) _armorProps[i].Go.Destroy();
				_armorProps.RemoveAt( i );
				removedProp = true;
				break;
			}
		}
		// Uncover any underlying hat/glasses/body accessory that was hidden under the looted armor piece
		if ( removedProp && _attachmentsBuilt )
			RebuildCorpseAccessories();
	}

	private static void RegisterCorpse( ZCorpse corpse )
	{
		if ( !corpse.IsValid() ) return;
		var scene = corpse.Scene;
		for ( int i = AllCorpses.Count - 1; i >= 0; i-- )
		{
			var c = AllCorpses[i];
			if ( !c.IsValid() || c.Scene != scene )
				AllCorpses.RemoveAt( i );
		}
		if ( !AllCorpses.Contains( corpse ) )
			AllCorpses.Add( corpse );
		while ( AllCorpses.Count > MaxCorpses )
		{
			var old = AllCorpses[0];
			AllCorpses.RemoveAt( 0 );
			if ( old.IsValid() && old != corpse ) old.GameObject.Destroy();
		}
	}

	/// <summary>
	/// Wakes sleeping physics bodies on a live corpse (when shot, exploded, grabbed, bashed, or struck).
	/// </summary>
	public void WakePhysics()
	{
		if ( !Networking.IsHost || !Physics.IsValid() ) return;
		foreach ( var part in Physics.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			if ( part.Component.PhysicsBody is { } pb )
				pb.Sleeping = false;
		}
	}

	private Rigidbody GetBoneBody( string boneName )
	{
		if ( !Physics.IsValid() || Physics.Model is null || string.IsNullOrEmpty( boneName ) ) return null;
		var vb = ZValveBipedRetarget.ToValveBoneName( boneName );
		var bone = ZBoneUtil.GetBone( Physics.Model, vb ) ?? ZBoneUtil.GetBone( Physics.Model, boneName );
		if ( bone is null ) return null;
		foreach ( var part in Physics.Bodies )
			if ( part.Bone == bone.Index && part.Component.IsValid() ) return part.Component;
		return null;
	}

	private void ApplyDisabledLimbPhysics()
	{
		if ( HeadExploded )
			DisableBonePhysics( "ValveBiped.Bip01_Head1", "head" );
		if ( IsValveModel )
		{
			if ( AmpLArm ) DisableBonePhysics( "ValveBiped.Bip01_L_Forearm", "ValveBiped.Bip01_L_Hand" );
			if ( AmpRArm ) DisableBonePhysics( "ValveBiped.Bip01_R_Forearm", "ValveBiped.Bip01_R_Hand" );
			if ( AmpLLeg ) DisableBonePhysics( "ValveBiped.Bip01_L_Calf", "ValveBiped.Bip01_L_Foot" );
			if ( AmpRLeg ) DisableBonePhysics( "ValveBiped.Bip01_R_Calf", "ValveBiped.Bip01_R_Foot" );
		}
	}

	private void DisableBonePhysics( params string[] bones )
	{
		if ( !Physics.IsValid() ) return;
		foreach ( var b in bones )
		{
			var rb = GetBoneBody( b );
			if ( !rb.IsValid() ) continue;
			rb.MassOverride = 0.1f;
			rb.Tags.Add( "effect" );
			rb.Tags.Add( "noclip" );
			if ( rb.PhysicsBody is not null ) rb.PhysicsBody.EnableSolidCollisions = false;
		}
	}

	private void ApplyBrokenNeckJoint()
	{
		if ( !Physics.IsValid() ) return;
		var headRb = GetBoneBody( "head" );
		var spineRb = GetBoneBody( "spine_2" ) ?? GetBoneBody( "ValveBiped.Bip01_Spine2" );
		if ( !headRb.IsValid() || !spineRb.IsValid() ) return;
		ZFakeRagdoll.CreateAnatomicalBrokenNeckJoint( Physics, headRb, spineRb, IsValveModel, ref _neckJoint );
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsValid() )
		{
			EnsureRegistryScene( Scene );
			if ( !_registry.Contains( this ) )
				_registry.Add( this );
		}
	}

	protected override void OnDisabled()
	{
		_registry.Remove( this );
	}

	protected override void OnStart()
	{
		Renderer ??= GetComponent<SkinnedModelRenderer>();
		Physics ??= GetComponent<ModelPhysics>();
		if ( Physics.IsValid() )
		{
			foreach ( var part in Physics.Bodies )
			{
				if ( !part.Component.IsValid() ) continue;
				part.Component.Tags.Add( "ragdoll" );
				part.Component.Tags.Add( "ragdoll_pass" );
			}
			// Run DisableBonePhysics on BOTH Host and remote clients so client traces/decals never hit shrunk head/limbs
			ApplyDisabledLimbPhysics();
			if ( Networking.IsHost ) AttachImpactRelays();
		}
		if ( !Networking.IsHost )
			SyncRemoteAppearanceAndAttachments();
		if ( Renderer.IsValid() ) ZFakeRagdoll.SanitizeRagdollBoneObjects( Renderer );
		if ( Networking.IsHost ) RegisterCorpse( this );
		// Discover cloned BoneMerge clothing overlays (e.g. BandageOverlay / TeamBandOverlay) on both Host & Clients
		_clonedBoneMergeOverlays.Clear();
		if ( IsValveModel && Renderer.IsValid() )
		{
			foreach ( var ch in GameObject.Children )
			{
				if ( !ch.IsValid() || !ch.Tags.Has( "clothing" ) ) continue;
				if ( ch.Name.StartsWith( "CorpseArmorBM_", StringComparison.Ordinal ) || ch.Name.StartsWith( "CorpseAccBM_", StringComparison.Ordinal ) ) continue;
				var cSmr = ch.GetComponent<SkinnedModelRenderer>();
				if ( cSmr.IsValid() && cSmr.BoneMergeTarget == Renderer )
					_clonedBoneMergeOverlays.Add( cSmr );
			}
		}
		_wasHeadExploded = HeadExploded;
		_appliedWornArmorCsv = WornArmorCsv ?? "";
		if ( HeadExploded )
			EnsureHeadStump();
		RebuildCorpseAttachments();
		SnapshotAppliedCorpseState();
	}

	private int GetCorpseAmpMask()
		=> (AmpLArm ? 1 : 0) | (AmpRArm ? 2 : 0) | (AmpLLeg ? 4 : 0) | (AmpRLeg ? 8 : 0);

	private void SnapshotAppliedCorpseState()
	{
		_appliedGModGen = ZGModContent.IndexGeneration;
		_appliedIsValve = IsValveModel;
		_appliedCitizenKey = CitizenModelKey;
		_appliedJacketKey = JacketKey;
		_appliedPantsKey = PantsKey;
		_appliedBootsKey = BootsKey;
		_appliedFacemap = FacemapIndex;
		_appliedGloves = GloveIndex;
		_appliedPlayerClass = PlayerClass;
		_appliedSlugVar = SlugcatVariant;
		_appliedDisguised = Disguised;
		_appliedHatAcc = HatAccessory;
		_appliedFaceAcc = FaceAccessory;
		_appliedBodyAcc = BodyAccessory;
		_appliedBandagedMask = BandagedMask;
		_appliedTourniquetMask = TourniquetMask;
		_appliedAmpMask = GetCorpseAmpMask();
		_appliedHandcuffed = Handcuffed;
		_appliedPlayerColor = PlayerColor;
		_appliedRendererModel = Renderer.IsValid() ? Renderer.Model : null;
	}

	private void SyncRemoteAppearanceAndAttachments()
	{
		if ( Networking.IsHost || Application.IsDedicatedServer || !Renderer.IsValid() ) return;

		// If Host spawned a GMod Workshop model this client doesn't have mounted, swap cleanly to a local fallback
		if ( (Renderer.Model is null || Renderer.Model.IsError) && ZGModContent.IsInitialized && !_fallbackModelRequested )
		{
			_fallbackModelRequested = true;
			var (canonical, _, isFem) = ZPlayer.ResolvePlayerModelPath( PlayerClass, SlugcatVariant, CitizenModelKey, Disguised );
			string resolved = (ZGModContent.IsGModMounted || ZGModContent.IsCssMounted || ZGModContent.IsHl2Mounted)
				? ZPlayer.ResolveFallbackValveModelPath( canonical, isFem )
				: null;
			if ( !string.IsNullOrEmpty( resolved ) )
			{
				var mdl = ZGModContent.GetModelOrFallback( resolved, ZModels.Human, loaded =>
				{
					if ( Renderer.IsValid() && loaded is not null )
					{
						Renderer.Model = loaded;
						_materialsApplied = false;
						_nextMatRetryAt = 0f;
					}
				}, out bool ok );
				if ( ok && mdl is not null ) Renderer.Model = mdl;
			}
			else
			{
				Renderer.Model = Model.Load( ZModels.Human );
			}
		}

		bool genChanged = _appliedGModGen != ZGModContent.IndexGeneration;
		bool modelChanged = _appliedRendererModel != Renderer.Model;
		bool matDirty = genChanged || modelChanged || _appliedIsValve != IsValveModel
			|| !string.Equals( _appliedCitizenKey, CitizenModelKey, StringComparison.Ordinal )
			|| !string.Equals( _appliedJacketKey, JacketKey, StringComparison.Ordinal )
			|| !string.Equals( _appliedPantsKey, PantsKey, StringComparison.Ordinal )
			|| !string.Equals( _appliedBootsKey, BootsKey, StringComparison.Ordinal )
			|| _appliedFacemap != FacemapIndex
			|| _appliedGloves != GloveIndex
			|| _appliedPlayerClass != PlayerClass
			|| _appliedSlugVar != SlugcatVariant
			|| _appliedDisguised != Disguised
			|| _appliedPlayerColor != PlayerColor;

		int curAmp = GetCorpseAmpMask();
		bool attDirty = genChanged || _appliedIsValve != IsValveModel
			|| _appliedPlayerClass != PlayerClass
			|| !string.Equals( _appliedHatAcc, HatAccessory, StringComparison.Ordinal )
			|| !string.Equals( _appliedFaceAcc, FaceAccessory, StringComparison.Ordinal )
			|| !string.Equals( _appliedBodyAcc, BodyAccessory, StringComparison.Ordinal )
			|| !string.Equals( _appliedJacketKey, JacketKey, StringComparison.Ordinal )
			|| _appliedBandagedMask != BandagedMask
			|| _appliedTourniquetMask != TourniquetMask
			|| _appliedAmpMask != curAmp
			|| _appliedHandcuffed != Handcuffed
			|| _appliedPlayerColor != PlayerColor;

		if ( matDirty || (!_materialsApplied && _matRetryCount < 16 && Time.Now >= _nextMatRetryAt) )
		{
			if ( matDirty ) _matRetryCount = 0;
			if ( Renderer.Model is not null && !Renderer.Model.IsError && IsValveModel
				&& (PlayerClass == ZPlayerClassId.Slugcat || !string.IsNullOrEmpty( CitizenModelKey )) )
			{
				var (_, isClass, _) = ZPlayer.ResolvePlayerModelPath( PlayerClass, SlugcatVariant, CitizenModelKey, Disguised );
				_materialsApplied = ZPlayer.ApplyCitizenMaterials( Renderer, CitizenModelKey, JacketKey, PantsKey, BootsKey, FacemapIndex, GloveIndex, isClass, PlayerClass, SlugcatVariant, PlayerColor );
				if ( !_materialsApplied )
				{
					_matRetryCount++;
					_nextMatRetryAt = Time.Now + 0.25f;
				}
			}
			else if ( Renderer.Model is not null && !IsValveModel )
			{
				_materialsApplied = true;
			}
		}

		if ( attDirty && _attachmentsBuilt )
		{
			if ( _appliedAmpMask != curAmp || _appliedIsValve != IsValveModel )
				ApplyDisabledLimbPhysics();
			RebuildCorpseAttachments();
		}

		if ( matDirty || attDirty )
			SnapshotAppliedCorpseState();
	}

	protected override void OnDestroy()
	{
		_registry.Remove( this );
		AllCorpses.Remove( this );
		if ( _neckJoint is not null )
		{
			try { _neckJoint.Remove(); } catch { }
			_neckJoint = null;
		}
		if ( _headStumpGo.IsValid() ) _headStumpGo.Destroy();
		_headStumpGo = null;
		if ( _cuffPropGo.IsValid() ) _cuffPropGo.Destroy();
		_cuffPropGo = null;
		ClearAttachmentObjects();
	}

	private void ClearAttachmentObjects()
	{
		foreach ( var x in _limbStumps ) if ( x.Go.IsValid() ) x.Go.Destroy();
		_limbStumps.Clear();
		foreach ( var x in _tourniquetProps ) if ( x.Go.IsValid() ) x.Go.Destroy();
		_tourniquetProps.Clear();
		foreach ( var x in _accessoryProps ) if ( x.Go.IsValid() ) x.Go.Destroy();
		_accessoryProps.Clear();
		if ( _cuffPropGo.IsValid() ) _cuffPropGo.Destroy();
		_cuffPropGo = null;
		for ( int i = _clonedBoneMergeOverlays.Count - 1; i >= 0; i-- )
		{
			var ov = _clonedBoneMergeOverlays[i];
			if ( ov.IsValid() && (ov.GameObject.Name == "CorpseBandageOverlay" || ov.GameObject.Name == "CorpseTeamBandOverlay") )
			{
				ov.GameObject.Destroy();
				_clonedBoneMergeOverlays.RemoveAt( i );
			}
		}
		ClearArmorProps();
	}

	private static bool ModelHasValveBones( Model mdl )
	{
		if ( mdl is null ) return false;
		foreach ( var b in mdl.Bones.AllBones )
			if ( ZBoneUtil.HasValveBipedPrefix( b.Name ) )
				return true;
		return false;
	}

	private static void ApplySubMat0( ModelRenderer mr, Material matOv )
	{
		if ( !mr.IsValid() || matOv is null ) return;
		mr.Materials.SetOverride( 0, matOv );
		mr.Materials.Apply();
	}

	private void ClearArmorProps()
	{
		foreach ( var x in _armorProps ) if ( x.Go.IsValid() ) x.Go.Destroy();
		_armorProps.Clear();
	}

	private void RebuildWornArmorProps()
	{
		ClearArmorProps();
		_appliedWornArmorCsv = WornArmorCsv ?? "";
		if ( !IsValveModel || !Renderer.IsValid() || Application.IsDedicatedServer ) return;
		if ( ZPlayer.ShouldSkipAllArmorRender( PlayerClass, Disguised ) ) return;
		if ( string.IsNullOrWhiteSpace( WornArmorCsv ) ) return;

		var ids = WornArmorCsv.Split( ',', StringSplitOptions.RemoveEmptyEntries );
		foreach ( var rawId in ids )
		{
			var armorId = rawId.Trim();
			var def = ZArmorDatabase.Get( armorId );
			if ( def is null || def.IsInbuilt ) continue;
			if ( ZPlayer.ShouldSkipArmorPiece( PlayerClass, def.Slot, armorId ) ) continue;
			if ( HeadExploded && def.Slot is ZArmorSlot.Head or ZArmorSlot.Face or ZArmorSlot.Eyes or ZArmorSlot.Ears ) continue;

			string mp = ZPlayer.ResolveWornArmorModelPath( armorId, IsFemale );
			if ( string.IsNullOrEmpty( mp ) ) continue;

			var fit = ZPlayer.ResolveArmorFit( armorId, def.Slot, IsFemale );
			string matPath = fit.MatOverride;
			if ( string.IsNullOrEmpty( matPath ) && ZGModAssets.Armor.TryGetValue( armorId, out var aAsset ) )
				matPath = aAsset.MaterialOverride;
			Material matOv = string.IsNullOrEmpty( matPath ) ? null : ZGModContent.ResolveMaterial( matPath );
			int armorSkin = armorId == "helmet2" ? Helmet2Skins[Math.Abs( SkinSeed ) % Helmet2Skins.Length] : -1;

			// Exact binary-verified BoneMerge set shared with ZPlayer
			bool isBoneMerge = ZPlayer.IsBoneMergeArmor( armorId, IsFemale );
			if ( isBoneMerge )
			{
				var go = new GameObject( true, $"CorpseArmorBM_{armorId}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "clothing" );
				var smr = go.AddComponent<SkinnedModelRenderer>();
				smr.BoneMergeTarget = Renderer;
				smr.UseAnimGraph = false;
				smr.RenderType = ModelRenderer.ShadowRenderType.Off;
				void ApplyBmMat( Model loaded )
				{
					smr.Model = loaded;
					if ( armorSkin >= 0 ) ZGModContent.ApplySkin( smr, armorSkin );
					ZGModContent.FixMissingMaterials( smr, false );
					ApplySubMat0( smr, matOv );
				}
				var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
				{
					if ( go.IsValid() && smr.IsValid() ) ApplyBmMat( loaded );
				}, out bool ok );
				if ( ok && mdl is not null ) ApplyBmMat( mdl );
				_armorProps.Add( new CorpseArmorProp
				{
					Go = go, Smr = smr, ArmorId = armorId, Slot = def.Slot, Fit = fit, IsBoneMerge = true
				} );
			}
			else
			{
				var go = new GameObject( true, $"CorpseArmor_{armorId}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "clothing" );
				var mr = go.AddComponent<ModelRenderer>();
				mr.RenderType = ModelRenderer.ShadowRenderType.Off;
				void ApplyPropMat( Model loaded )
				{
					mr.Model = loaded;
					if ( armorSkin >= 0 ) ZGModContent.ApplySkin( mr, armorSkin );
					ZGModContent.FixMissingMaterials( mr, false );
					ApplySubMat0( mr, matOv );
				}
				var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
				{
					if ( go.IsValid() && mr.IsValid() ) ApplyPropMat( loaded );
				}, out bool ok );
				if ( ok && mdl is not null ) ApplyPropMat( mdl );
				_armorProps.Add( new CorpseArmorProp
				{
					Go = go, Mr = mr, ArmorId = armorId, Slot = def.Slot, Fit = fit, IsBoneMerge = false
				} );
			}
		}
	}

	private void RebuildCorpseAttachments()
	{
		_attachmentsBuilt = true;
		ClearAttachmentObjects();
		if ( !IsValveModel || Application.IsDedicatedServer ) return;

		// Preserve amputated limb flesh stumps (matching ZPlayer.RebuildTourniquetsAndStumps)
		string sMdl = ZGModContent.ResolvePath( ZGModAssets.MdlLimbStump );
		var flesh = ZGModContent.ResolveMaterial( ZGModAssets.MatFlesh );
		if ( !string.IsNullOrEmpty( sMdl ) )
		{
			void AddStump( bool cond, string parentBone, Vector3 mPos, Vector3 fPos )
			{
				if ( !cond ) return;
				var go = new GameObject( true, $"CorpseStump_{parentBone}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "effect" );
				var mr = go.AddComponent<ModelRenderer>();
				void ApplyStumpMat( Model loaded )
				{
					mr.Model = loaded;
					ZGModContent.FixMissingMaterials( mr, false );
					if ( flesh is not null ) mr.MaterialOverride = flesh;
					else mr.Tint = new Color( 0.42f, 0.04f, 0.04f );
				}
				var mdl = ZGModContent.GetModelOrFallback( sMdl, null, l =>
				{
					if ( mr.IsValid() ) ApplyStumpMat( l );
				}, out bool ok );
				if ( ok && mdl is not null ) ApplyStumpMat( mdl );
				_limbStumps.Add( (go, parentBone, IsFemale ? fPos : mPos, new Angles( 0, 90, 0 ), 0.8f) );
			}
			AddStump( AmpLArm, "ValveBiped.Bip01_L_UpperArm", new Vector3( 11, 0, -1 ), new Vector3( 11, 0.5f, -0.5f ) );
			AddStump( AmpRArm, "ValveBiped.Bip01_R_UpperArm", new Vector3( 11, 0.5f, 0.5f ), new Vector3( 11, 0.5f, 0.5f ) );
			AddStump( AmpLLeg, "ValveBiped.Bip01_L_Thigh", new Vector3( 17.5f, 0, 0 ), new Vector3( 15.5f, 0, 0 ) );
			AddStump( AmpRLeg, "ValveBiped.Bip01_R_Thigh", new Vector3( 17.5f, 0, 0 ), new Vector3( 15.5f, 0, 0 ) );
		}

		// Preserve applied tourniquets
		if ( TourniquetMask != 0 )
		{
			string tMdl = ZGModContent.ResolvePath( ZGModAssets.MdlTourniquetPut );
			if ( !string.IsNullOrEmpty( tMdl ) )
			{
				for ( int i = 0; i < TourniquetSlots.Length; i++ )
				{
					if ( (TourniquetMask & (1 << i)) == 0 ) continue;
					var s = TourniquetSlots[i];
					var go = new GameObject( true, $"CorpseTourniquet_{i}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
					go.Tags.Add( "effect" );
					var mr = go.AddComponent<ModelRenderer>();
					var mdl = ZGModContent.GetModelOrFallback( tMdl, null, l => { if ( mr.IsValid() ) { mr.Model = l; ZGModContent.FixMissingMaterials( mr, false ); } }, out bool ok );
					if ( ok && mdl is not null ) { mr.Model = mdl; ZGModContent.FixMissingMaterials( mr, false ); }
					_tourniquetProps.Add( (go, s.Bone, s.Pos, s.Ang, s.Scale) );
				}
			}
		}

		// Preserve bandages & team armbands on ALL deaths (including faked deaths and remote clients! #438 #4)
		if ( Renderer.IsValid() && PlayerClass != ZPlayerClassId.Slugcat )
		{
			if ( BandagedMask != 0 )
			{
				string bPath = ZGModContent.ResolvePath( IsFemale ? ZGModAssets.MdlBandageFemale : ZGModAssets.MdlBandageMale );
				if ( !string.IsNullOrEmpty( bPath ) )
				{
					var bGo = new GameObject( true, "CorpseBandageOverlay" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
					bGo.Tags.Add( "clothing" );
					var bSmr = bGo.AddComponent<SkinnedModelRenderer>();
					bSmr.BoneMergeTarget = Renderer;
					bSmr.UseAnimGraph = false;
					void ApplyCorpseBandages( Model loaded )
					{
						bSmr.Model = loaded;
						ZGModContent.FixMissingMaterials( bSmr, false );
						string suffix = IsFemale ? "-f" : "";
						bool isCiv = PlayerClass is ZPlayerClassId.Default or ZPlayerClassId.Doctor or ZPlayerClassId.Rebel or ZPlayerClassId.Refuge or ZPlayerClassId.Police;
						for ( int i = 0; i < BandageBgNames.Length; i++ )
						{
							bool on = (BandagedMask & (1 << i)) != 0;
							if ( on )
							{
								if ( AmpLArm && i is 4 or 5 ) on = false;
								if ( AmpRArm && i is 7 or 8 ) on = false;
								if ( AmpLLeg && i == 10 ) on = false;
								if ( AmpRLeg && i == 12 ) on = false;
								if ( !isCiv && i is 5 or 8 ) on = false;
							}
							bSmr.SetBodyGroup( BandageBgNames[i] + suffix, on ? 1 : 0 );
						}
					}
					var bMdl = ZGModContent.GetModelOrFallback( bPath, null, loaded => { if ( bSmr.IsValid() ) ApplyCorpseBandages( loaded ); }, out bool bOk );
					if ( bOk && bMdl is not null ) ApplyCorpseBandages( bMdl );
					_clonedBoneMergeOverlays.Add( bSmr );
				}
			}
			if ( HasTeamBand )
			{
				string tPath = ZGModContent.ResolvePath( IsFemale ? ZGModAssets.MdlTeamBandFemale : ZGModAssets.MdlTeamBandMale );
				if ( !string.IsNullOrEmpty( tPath ) )
				{
					var tGo = new GameObject( true, "CorpseTeamBandOverlay" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
					tGo.Tags.Add( "clothing" );
					var tSmr = tGo.AddComponent<SkinnedModelRenderer>();
					tSmr.BoneMergeTarget = Renderer;
					tSmr.UseAnimGraph = false;
					tSmr.Tint = ZMath.TeamColor( Team );
					var tMdl = ZGModContent.GetModelOrFallback( tPath, null, loaded =>
					{
						if ( tSmr.IsValid() ) { tSmr.Model = loaded; ZGModContent.FixMissingMaterials( tSmr, false ); tSmr.Tint = ZMath.TeamColor( Team ); }
					}, out bool tOk );
					if ( tOk && tMdl is not null ) { tSmr.Model = tMdl; ZGModContent.FixMissingMaterials( tSmr, false ); tSmr.Tint = ZMath.TeamColor( Team ); }
					_clonedBoneMergeOverlays.Add( tSmr );
				}
			}
		}

		// Preserve 3D w_handcuffs.mdl prop on handcuffed corpses (#449 #6)
		if ( Handcuffed && !AmpLArm && !AmpRArm )
		{
			string cPath = ZGModContent.ResolvePath( "mount://gmod/models/weapons/spy/w_handcuffs.mdl.vmdl" )
				?? ZGModContent.ResolvePath( "mount://gmod/models/grinchfox/weapons/handcuffs/dropped_handcuffs.mdl.vmdl" );
			if ( !string.IsNullOrEmpty( cPath ) )
			{
				_cuffPropGo = new GameObject( true, "CorpseHandcuffs" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
				_cuffPropGo.Tags.Add( "effect" );
				var cMr = _cuffPropGo.AddComponent<ModelRenderer>();
				var cMdl = ZGModContent.GetModelOrFallback( cPath, null, loaded =>
				{
					if ( cMr.IsValid() ) { cMr.Model = loaded; ZGModContent.FixMissingMaterials( cMr, false ); }
				}, out bool cOk );
				if ( cOk && cMdl is not null ) { cMr.Model = cMdl; ZGModContent.FixMissingMaterials( cMr, false ); }
			}
		}

		// Preserve worn armor visuals (excluding cranial armor if beheaded) & underlying accessories
		RebuildWornArmorProps();
		RebuildCorpseAccessories();
	}

	private void RebuildCorpseAccessories()
	{
		foreach ( var x in _accessoryProps ) if ( x.Go.IsValid() ) x.Go.Destroy();
		_accessoryProps.Clear();
		if ( !IsValveModel || Application.IsDedicatedServer ) return;

		// Preserve BOTH BoneMerge AND non-BoneMerge accessories (exact slot hiding matching ZPlayer + defensive ValveBiped check #438 #3/#4)
		bool hasHeadArmor = false, hasEarsArmor = false, hasFaceArmor = false, hasTorsoArmor = false, hasBackpackArmor = false;
		for ( int i = 0; i < _armorProps.Count; i++ )
		{
			switch ( _armorProps[i].Slot )
			{
				case ZArmorSlot.Head: hasHeadArmor = true; break;
				case ZArmorSlot.Ears: hasEarsArmor = true; break;
				case ZArmorSlot.Face:
				case ZArmorSlot.Eyes: hasFaceArmor = true; break;
				case ZArmorSlot.Torso: hasTorsoArmor = true; break;
				case ZArmorSlot.Backpack: hasBackpackArmor = true; break;
			}
		}
		if ( PlayerClass is ZPlayerClassId.Default or ZPlayerClassId.Doctor or ZPlayerClassId.Rebel or ZPlayerClassId.Refuge or ZPlayerClassId.Police )
		{
			string[] ids = [ HatAccessory, FaceAccessory, BodyAccessory ];
			foreach ( var aid in ids )
			{
				if ( string.IsNullOrEmpty( aid ) || aid == "none" ) continue;
				var def = ZGModCatalog.GetAccessory( aid );
				if ( def is null ) continue;
				string plc = def.Placement?.ToLowerInvariant() ?? "";
				if ( plc == "head" && (HeadExploded || hasHeadArmor) ) continue;
				if ( plc == "ears" && (HeadExploded || hasEarsArmor) ) continue;
				if ( plc == "face" && (HeadExploded || hasFaceArmor) ) continue;
				if ( plc == "torso" && hasTorsoArmor ) continue;
				if ( plc == "spine" && hasBackpackArmor ) continue;

				string mp = ZGModContent.ResolvePath( IsFemale && !string.IsNullOrEmpty( def.FemaleModel ) ? def.FemaleModel : def.Model );
				if ( string.IsNullOrEmpty( mp ) ) continue;

				Color tint = Color.White;
				if ( string.Equals( def.Id, "bandana", StringComparison.OrdinalIgnoreCase ) )
					tint = new Color( 0.2f, 0.2f, 0.2f );
				else if ( def.Colorable )
					tint = PlayerColor;
				Material accSubMat0 = string.Equals( def.Id, "cap cool", StringComparison.OrdinalIgnoreCase )
					? ZGModContent.ResolveMaterial( "mount://gmod/materials/distac/41/cap_fire.vmt.vmat" )
					: null;
				int accSkin = string.Equals( def.Id, "hood", StringComparison.OrdinalIgnoreCase )
					? (string.Equals( JacketKey, "cold", StringComparison.OrdinalIgnoreCase ) ? 0 : 1)
					: def.Skin;

				var preLoaded = ZGModContent.GetModelOrFallback( mp, null, null, out bool preOk );
				bool canBoneMerge = def.BoneMerge && Renderer.IsValid() && (!preOk || ModelHasValveBones( preLoaded ));
				if ( canBoneMerge )
				{
					var go = new GameObject( true, $"CorpseAccBM_{def.Id}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
					go.Tags.Add( "clothing" );
					var smr = go.AddComponent<SkinnedModelRenderer>();
					smr.BoneMergeTarget = Renderer;
					smr.UseAnimGraph = false;
					smr.RenderType = ModelRenderer.ShadowRenderType.Off;
					smr.Tint = tint;
					void ApplyAccBm( Model loaded )
					{
						smr.Model = loaded;
						if ( accSkin > 0 || string.Equals( def.Id, "hood", StringComparison.OrdinalIgnoreCase ) ) ZGModContent.ApplySkin( smr, accSkin );
						ZGModContent.ApplyBodyGroups( smr, def.BodyGroups );
						ZGModContent.FixMissingMaterials( smr, false );
						smr.Tint = tint;
						ApplySubMat0( smr, accSubMat0 );
					}
					var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
					{
						if ( smr.IsValid() ) ApplyAccBm( loaded );
					}, out bool ok );
					if ( ok && mdl is not null ) ApplyAccBm( mdl );
					_accessoryProps.Add( (go, def, true, smr, null) );
				}
				else
				{
					var go = new GameObject( true, $"CorpseAcc_{def.Id}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
					go.Tags.Add( "effect" );
					var mr = go.AddComponent<ModelRenderer>();
					mr.RenderType = ModelRenderer.ShadowRenderType.Off;
					mr.Tint = tint;
					void ApplyAccProp( Model loaded )
					{
						mr.Model = loaded;
						if ( accSkin > 0 ) ZGModContent.ApplySkin( mr, accSkin );
						ZGModContent.ApplyBodyGroups( mr, def.BodyGroups );
						ZGModContent.FixMissingMaterials( mr, false );
						mr.Tint = tint;
						ApplySubMat0( mr, accSubMat0 );
					}
					var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
					{
						if ( mr.IsValid() ) ApplyAccProp( loaded );
					}, out bool ok );
					if ( ok && mdl is not null ) ApplyAccProp( mdl );
					_accessoryProps.Add( (go, def, false, null, mr) );
				}
			}
		}
	}

	public bool TryGetLiveBoneWorld( string boneName, out Transform tx )
	{
		if ( Renderer.IsValid() && !string.IsNullOrEmpty( boneName ) )
		{
			var bo = ZBoneUtil.GetBoneObject( Renderer, boneName );
			if ( bo.IsValid() && ZFakeRagdoll.IsFinite( bo.WorldPosition ) && ZFakeRagdoll.IsFinite( bo.WorldRotation ) )
			{
				tx = bo.WorldTransform;
				return true;
			}
			if ( ZBoneUtil.TryGetBoneTransform( Renderer, boneName, out tx ) && ZFakeRagdoll.IsFinite( tx.Position ) && ZFakeRagdoll.IsFinite( tx.Rotation ) )
				return true;
		}
		tx = global::Transform.Zero;
		return false;
	}

	public void TriggerHeadExplosionFx( Vector3 force )
	{
		var neckPos = GetNeckTransform().Position;
		var safeForce = ZFakeRagdoll.IsFinite( force ) ? ZFakeRagdoll.ClampLen( force, 2500f ) : Vector3.Up * 800f;
		TriggerHeadExplosionFxRpc( neckPos, safeForce, false );
	}

	[Rpc.Broadcast]
	public void TriggerHeadExplosionFxRpc( Vector3 pos, Vector3 force, bool postMortem )
	{
		if ( Application.IsDedicatedServer ) return;
		EnsureHeadStump();
		var neckPos = ZFakeRagdoll.IsFinite( pos ) ? pos : GetNeckTransform().Position;
		var safeForce = ZFakeRagdoll.IsFinite( force ) ? ZFakeRagdoll.ClampLen( force, 2500f ) : Vector3.Up * 800f;
		ZGModContent.PlayRandomMountedSound( ZGModAssets.HeadExplodes, neckPos, 1.0f, Game.Random.Float( 0.95f, 1.05f ) );
		ZBloodSystem.SpawnGoreBurst( Scene, neckPos, safeForce, 0.5f );
		ZBloodSystem.SpawnMeatGore( Scene, neckPos, Game.Random.Int( 8, 10 ), safeForce, 1.0f );
	}

	[Rpc.Broadcast]
	private void BroadcastBloodDripRpc( Vector3 pos, Vector3 vel, bool arterial )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		if ( !ZFakeRagdoll.IsFinite( pos ) ) return;
		var safeVel = ZFakeRagdoll.IsFinite( vel ) ? ZFakeRagdoll.ClampLen( vel, 1500f ) : Vector3.Zero;
		ZBloodSystem.DripBlood( Scene, pos, safeVel, arterial, worldOnly: true );
	}

	[Rpc.Broadcast]
	private void BroadcastBloodImpactSprayRpc( Vector3 pos, Vector3 dir, float dmg )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		if ( !ZFakeRagdoll.IsFinite( pos ) ) return;
		var safeDir = (ZFakeRagdoll.IsFinite( dir ) && dir.LengthSquared > 1e-4f) ? dir.Normal : Vector3.Up;
		float safeDmg = float.IsFinite( dmg ) ? Math.Clamp( dmg, 5f, 80f ) : 20f;
		ZBloodSystem.SpawnBloodImpactSpray( Scene, pos, -safeDir, safeDir, safeDmg );
	}

	private void EnsureHeadStump()
	{
		if ( _headStumpGo.IsValid() || !IsValveModel || Application.IsDedicatedServer ) return;
		string stumpPath = ZGModContent.ResolvePath( ZGModAssets.MdlHeadBoom );
		if ( string.IsNullOrEmpty( stumpPath ) ) return;
		_headStumpGo = new GameObject( true, "HeadBoomStump" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
		_headStumpGo.Tags.Add( "effect" );
		// Snap onto live neck transform immediately so headboom.mdl never flashes at corpse local (0,0,0) for 1 frame!
		var nt = (TryComputeNonOverriddenNeckWorld( out var bn ) ? bn : GetNeckTransform()).WithScale( 1f );
		var off = IsFemale ? new Vector3( 4f, 0f, 0f ) : new Vector3( 5f, 0f, 0f );
		if ( ZFakeRagdoll.IsFinite( nt.Position ) && ZFakeRagdoll.IsFinite( nt.Rotation ) )
		{
			_headStumpGo.WorldPosition = nt.PointToWorld( off );
			_headStumpGo.WorldRotation = nt.Rotation * new Angles( 0f, 90f, 90f ).ToRotation();
		}
		var mr = _headStumpGo.AddComponent<ModelRenderer>();
		var mdl = ZGModContent.GetModelOrFallback( stumpPath, null, l =>
		{
			if ( mr.IsValid() ) { mr.Model = l; ZGModContent.FixMissingMaterials( mr, false ); }
		}, out bool ok );
		if ( ok && mdl is not null ) { mr.Model = mdl; ZGModContent.FixMissingMaterials( mr, false ); }
	}

	/// <summary>
	/// Computes live Neck1 world transform strictly from non-overridden torso bones (Spine4/Spine2) + immutable
	/// model bind offset so HeadExploded's -1 HU Neck1 SetBoneOverride NEVER feeds back into itself across frames!
	/// </summary>
	private bool TryComputeNonOverriddenNeckWorld( out Transform neckWorld )
	{
		neckWorld = global::Transform.Zero;
		if ( !IsValveModel || !Renderer.IsValid() || Renderer.Model is null ) return false;
		var mdl = Renderer.Model;
		var bNeck = ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Neck1" );
		if ( bNeck is null ) return false;

		string[] spineCandidates = [ "ValveBiped.Bip01_Spine4", "ValveBiped.Bip01_Spine2" ];
		// Pass 1: prefer direct non-overridden PhysicsBody (Spine2 on ValveBiped citizens); Pass 2: live BoneObject fallback
		for ( int pass = 0; pass < 2; pass++ )
		{
			foreach ( var spName in spineCandidates )
			{
				var bSpine = ZBoneUtil.GetBone( mdl, spName );
				if ( bSpine is null ) continue;

				Transform spWorld = global::Transform.Zero;
				bool gotSpine = false;
				if ( pass == 0 )
				{
					var rb = GetBoneBody( spName );
					if ( rb.IsValid() && rb.PhysicsBody is { } pb && ZFakeRagdoll.IsFinite( pb.Position ) && ZFakeRagdoll.IsFinite( pb.Rotation ) )
					{
						spWorld = new Transform( pb.Position, pb.Rotation.Normal, 1f );
						gotSpine = true;
					}
				}
				else if ( TryGetLiveBoneWorld( spName, out var spLive ) )
				{
					spWorld = spLive.WithScale( 1f );
					gotSpine = true;
				}
				if ( !gotSpine ) continue;

				var spineToNeck = bSpine.LocalTransform.WithScale( 1f ).ToLocal( bNeck.LocalTransform.WithScale( 1f ) );
				var candidate = spWorld.ToWorld( spineToNeck ).WithScale( 1f );
				if ( ZFakeRagdoll.IsFinite( candidate.Position ) && ZFakeRagdoll.IsFinite( candidate.Rotation ) )
				{
					neckWorld = candidate;
					return true;
				}
			}
		}
		return false;
	}

	public Transform GetNeckTransform()
	{
		if ( HeadExploded && TryComputeNonOverriddenNeckWorld( out var safeNeck ) ) return safeNeck;
		if ( TryGetLiveBoneWorld( "ValveBiped.Bip01_Neck1", out var nt ) ) return nt;
		if ( TryGetLiveBoneWorld( "neck_0", out var hn ) ) return hn;
		return new Transform( GetCenter() + Vector3.Up * 10f, Rotation.Identity );
	}

	/// <summary>Live "eyes" attachment transform computed from the live Head1 bone for 1P death camera parity.</summary>
	public Transform GetEyesTransform()
	{
		if ( Renderer.IsValid() && Renderer.Model is not null )
		{
			if ( _cachedEyesModel != Renderer.Model )
			{
				_cachedEyesModel = Renderer.Model;
				_hasEyesLocal = false;
				var eyesAtt = Renderer.Model.GetAttachment( "eyes" );
				var headBone = ZBoneUtil.GetBone( Renderer.Model, "ValveBiped.Bip01_Head1" ) ?? ZBoneUtil.GetBone( Renderer.Model, "head" );
				if ( eyesAtt.HasValue && headBone is not null )
				{
					var att = eyesAtt.Value.WithScale( 1f );
					var headBind = headBone.LocalTransform.WithScale( 1f );
					if ( ZFakeRagdoll.IsFinite( att.Position ) && ZFakeRagdoll.IsFinite( att.Rotation ) && att.Position.LengthSquared > 0.25f )
					{
						var asModelSpace = headBind.ToLocal( att );
						if ( ZFakeRagdoll.IsFinite( asModelSpace.Position ) && ZFakeRagdoll.IsFinite( asModelSpace.Rotation ) && asModelSpace.Position.Length <= 12f )
						{
							_headToEyesLocal = asModelSpace;
							_hasEyesLocal = true;
						}
						else if ( att.Position.Length <= 12f )
						{
							_headToEyesLocal = att;
							_hasEyesLocal = true;
						}
					}
				}
			}

			if ( TryGetLiveBoneWorld( IsValveModel ? "ValveBiped.Bip01_Head1" : "head", out var ht ) )
			{
				var h = ht.WithScale( 1f );
				if ( _hasEyesLocal )
					return h.ToWorld( _headToEyesLocal );
				if ( IsValveModel )
					return new Transform( h.Position + h.Rotation.Forward * 3.5f + h.Rotation.Right * 3.2f, Rotation.LookAt( h.Rotation.Right, h.Rotation.Forward ) );
				return new Transform( h.Position + h.Rotation.Forward * 3.5f + h.Rotation.Up * 3.2f, Rotation.LookAt( h.Rotation.Up, h.Rotation.Forward ) );
			}
		}
		return GetNeckTransform();
	}

	/// <summary>
	/// Called at Stage.UpdateBones(-9) (strictly BEFORE SceneAnimationSystem at 0) to apply headgib,
	/// Neck1 collar pullback, amputation shrinks, 1P death-cam head hide, and corpse prop alignment
	/// with zero 1-frame neck stretch or head flash.
	/// </summary>
	internal void ApplyVisualBoneOverrides()
	{
		if ( !Renderer.IsValid() ) return;

		bool hideDeathHead = (LocalFirstPersonDeathView || ZSpectator.LocalFirstPersonDeathCorpse == this) && !HeadExploded;

		if ( !hideDeathHead && _hadDeathHeadHidden )
		{
			_hadDeathHeadHidden = false;
			Renderer.SceneModel?.ClearBoneOverrides();
		}

		Transform? headCollapseAnchor = null;
		if ( HeadExploded )
		{
			// Exact headgib/init_sv.lua:158: pull Neck1 inward by Vector(-1,0,0) ONCE from non-overridden Spine2/Spine4 + bind offset
			// (NEVER read Neck1's own BoneObject back, which accumulates -1 HU/frame into outer space!),
			// and collapse Head1 + all descendants directly onto that pulled Neck1 pivot at Scale=0.0001f.
			if ( IsValveModel && Renderer.Model is not null && Renderer.SceneModel is not null
				&& TryComputeNonOverriddenNeckWorld( out var baseNeckWorld ) )
			{
				var pulledWorld = new Transform( baseNeckWorld.PointToWorld( new Vector3( -1f, 0f, 0f ) ), baseNeckWorld.Rotation, 1f );
				headCollapseAnchor = pulledWorld;
				var neckBone = ZBoneUtil.GetBone( Renderer.Model, "ValveBiped.Bip01_Neck1" );
				if ( neckBone is not null )
				{
					var localNeck = Renderer.WorldTransform.WithScale( 1f ).ToLocal( pulledWorld );
					localNeck.Scale = Vector3.One;
					if ( ZFakeRagdoll.IsFinite( localNeck.Position ) && ZFakeRagdoll.IsFinite( localNeck.Rotation ) )
						Renderer.SceneModel.SetBoneOverride( neckBone.Index, in localNeck );
				}
				ZFakeRagdoll.ShrinkBoneTreeToAnchor( Renderer, "ValveBiped.Bip01_Head1", pulledWorld, 0.0001f );
				if ( _headStumpGo.IsValid() )
				{
					var off = IsFemale ? new Vector3( 4f, 0f, 0f ) : new Vector3( 5f, 0f, 0f );
					_headStumpGo.WorldPosition = baseNeckWorld.PointToWorld( off );
					_headStumpGo.WorldRotation = baseNeckWorld.Rotation * new Angles( 0f, 90f, 90f ).ToRotation();
				}
			}
			else
			{
				ZFakeRagdoll.ShrinkBoneTreeInPlace( Renderer, IsValveModel ? "ValveBiped.Bip01_Head1" : "head" );
				if ( _headStumpGo.IsValid() )
				{
					var nt = GetNeckTransform().WithScale( 1f );
					var off = IsFemale ? new Vector3( 4f, 0f, 0f ) : new Vector3( 5f, 0f, 0f );
					_headStumpGo.WorldPosition = nt.PointToWorld( off );
					_headStumpGo.WorldRotation = nt.Rotation * new Angles( 0f, 90f, 90f ).ToRotation();
				}
			}
		}
		else if ( hideDeathHead )
		{
			_hadDeathHeadHidden = true;
			ZFakeRagdoll.ShrinkBoneTreeInPlace( Renderer, IsValveModel ? "ValveBiped.Bip01_Head1" : "head" );
		}

		if ( IsValveModel )
		{
			if ( AmpLArm ) ZFakeRagdoll.ShrinkBoneTreeInPlace( Renderer, "ValveBiped.Bip01_L_Forearm" );
			if ( AmpRArm ) ZFakeRagdoll.ShrinkBoneTreeInPlace( Renderer, "ValveBiped.Bip01_R_Forearm" );
			if ( AmpLLeg ) ZFakeRagdoll.ShrinkBoneTreeInPlace( Renderer, "ValveBiped.Bip01_L_Calf" );
			if ( AmpRLeg ) ZFakeRagdoll.ShrinkBoneTreeInPlace( Renderer, "ValveBiped.Bip01_R_Calf" );

			void AlignList( List<(GameObject Go, string Bone, Vector3 Pos, Angles Ang, float Scale)> list )
			{
				for ( int i = 0; i < list.Count; i++ )
				{
					var (go, bone, pos, ang, sc) = list[i];
					if ( !go.IsValid() ) continue;
					if ( TryGetLiveBoneWorld( bone, out var bt ) )
					{
						var b = bt.WithScale( 1f );
						go.WorldPosition = b.PointToWorld( pos );
						go.WorldRotation = b.Rotation * ang.ToRotation();
						go.WorldScale = sc;
					}
				}
			}
			AlignList( _limbStumps );
			AlignList( _tourniquetProps );

			for ( int i = 0; i < _accessoryProps.Count; i++ )
			{
				var (go, def, isBm, smr, mr) = _accessoryProps[i];
				if ( !go.IsValid() ) continue;
				bool hideHeadAcc = hideDeathHead && def.NoRenderFp;
				if ( isBm )
				{
					if ( smr.IsValid() )
					{
						smr.RenderType = hideHeadAcc ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.Off;
						ZFakeRagdoll.SyncBoneMergeChildToRagdoll( smr, Renderer, HeadExploded || hideHeadAcc, headCollapseAnchor );
					}
					continue;
				}
				if ( mr.IsValid() )
					mr.RenderType = hideHeadAcc ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.Off;
				if ( TryGetLiveBoneWorld( def.Bone, out var bt ) )
				{
					var b = bt.WithScale( 1f );
					go.WorldPosition = b.PointToWorld( IsFemale ? def.FemalePos : def.MalePos );
					go.WorldRotation = b.Rotation * (IsFemale ? def.FemaleAng : def.MaleAng).ToRotation();
					go.WorldScale = IsFemale ? def.FemaleScale : def.MaleScale;
				}
			}

			for ( int i = 0; i < _armorProps.Count; i++ )
			{
				var ap = _armorProps[i];
				if ( !ap.Go.IsValid() ) continue;
				bool hideHeadArmor = hideDeathHead && ap.Fit.NoRenderFp;
				if ( ap.IsBoneMerge )
				{
					var smr = ap.Smr;
					if ( smr.IsValid() )
					{
						smr.RenderType = hideHeadArmor ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.Off;
						ZFakeRagdoll.SyncBoneMergeChildToRagdoll( smr, Renderer, HeadExploded || hideHeadArmor, headCollapseAnchor );
					}
					continue;
				}
				var mr = ap.Mr;
				if ( mr.IsValid() )
					mr.RenderType = hideHeadArmor ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.Off;
				if ( TryGetLiveBoneWorld( ap.Fit.Bone, out var bt ) )
					ZPlayer.ApplyArmorPropTransform( ap.Go, bt, in ap.Fit );
			}

			// Align 3D handcuffs prop onto live R_Hand for handcuffed corpses
			if ( _cuffPropGo.IsValid() && TryGetLiveBoneWorld( "ValveBiped.Bip01_R_Hand", out var rhTx ) )
			{
				var r = rhTx.WithScale( 1f );
				_cuffPropGo.WorldPosition = r.Position;
				_cuffPropGo.WorldRotation = Rotation.FromAxis( r.Rotation.Right, -20f ) * r.Rotation;
			}

			// Sync cloned & rebuilt BoneMerge overlays (BandageOverlay / TeamBandOverlay) onto live corpse physics bones
			// so corpse bandages NEVER hover frozen in mid-air at the standing spawn origin!
			for ( int i = _clonedBoneMergeOverlays.Count - 1; i >= 0; i-- )
			{
				var cSmr = _clonedBoneMergeOverlays[i];
				if ( !cSmr.IsValid() ) { _clonedBoneMergeOverlays.RemoveAt( i ); continue; }
				if ( !cSmr.GameObject.Enabled ) continue;
				cSmr.RenderType = ModelRenderer.ShadowRenderType.Off;
				ZFakeRagdoll.SyncBoneMergeChildToRagdoll( cSmr, Renderer, HeadExploded || hideDeathHead, headCollapseAnchor );
			}
		}
	}

	public void RefreshAppearanceOnRenderer()
	{
		if ( !Renderer.IsValid() || !IsValveModel ) return;
		var (canonical, isClass, isFem) = ZPlayer.ResolvePlayerModelPath( PlayerClass, SlugcatVariant, CitizenModelKey, Disguised );
		IsFemale = isFem;
		string resolved = ZPlayer.ResolveFallbackValveModelPath( canonical, isFem );
		if ( !string.IsNullOrEmpty( resolved ) )
		{
			var mdl = ZGModContent.GetModelOrFallback( resolved, null, m =>
			{
				if ( Renderer.IsValid() )
				{
					Renderer.Model = m;
					_materialsApplied = ZPlayer.ApplyCitizenMaterials( Renderer, CitizenModelKey, JacketKey, PantsKey, BootsKey, FacemapIndex, GloveIndex, isClass, PlayerClass, SlugcatVariant, PlayerColor );
				}
			}, out bool ok );
			if ( ok && mdl is not null ) Renderer.Model = mdl;
		}
		_materialsApplied = ZPlayer.ApplyCitizenMaterials( Renderer, CitizenModelKey, JacketKey, PantsKey, BootsKey, FacemapIndex, GloveIndex, isClass, PlayerClass, SlugcatVariant, PlayerColor );
		RebuildCorpseAttachments();
		SnapshotAppliedCorpseState();
	}

	protected override void OnFixedUpdate()
	{
		Server_OnFixedUpdate();
	}
	private bool IsPointInWater( Vector3 pos )
	{
		if ( !Scene.IsValid() || !ZFakeRagdoll.IsFinite( pos ) ) return false;
		return Scene.Trace.Sphere( 2f, pos, pos ).WithTag( "water" ).HitTriggersOnly().Run().Hit;
	}

	protected override void OnUpdate()
	{
		float now = Time.Now;
		float dt = Math.Clamp( Time.Delta, 0f, 0.1f );
		if ( _appliedAppearanceRev != AppearanceRevision )
		{
			_appliedAppearanceRev = AppearanceRevision;
			RefreshAppearanceOnRenderer();
		}
		else if ( !Networking.IsHost )
		{
			SyncRemoteAppearanceAndAttachments();
		}
		if ( HeadExploded != _wasHeadExploded )
		{
			_wasHeadExploded = HeadExploded;
			if ( HeadExploded )
			{
				DisableBonePhysics( "ValveBiped.Bip01_Head1", "head" );
				EnsureHeadStump();
				RebuildCorpseAttachments();
			}
		}
		if ( HeadExploded && IsValveModel && !_headStumpGo.IsValid() )
		{
			EnsureHeadStump();
		}
		if ( !_attachmentsBuilt )
		{
			RebuildCorpseAttachments();
		}
		else if ( !string.Equals( _appliedWornArmorCsv, WornArmorCsv ?? "", StringComparison.Ordinal ) )
		{
			// Remote clients (and host if synced externally) drop looted armor visually & uncover underlying accessories!
			RebuildWornArmorProps();
			RebuildCorpseAccessories();
		}

		// Host-authoritative synced FountainPulse decay
		if ( Networking.IsHost && FountainPulse > 0f && (HeadExploded || AmpLArm || AmpRArm || AmpLLeg || AmpRLeg) )
			FountainPulse = Math.Max( 0f, FountainPulse - dt * 4.5f );

		// Continuous beheaded neck blood fountain (exact cl_main.lua:656-667, 840-862)
		if ( !Application.IsDedicatedServer && HeadExploded && FountainPulse > 2f && Blood > 100f && now >= _nextFountain )
		{
			float mul = 0.75f / MathF.Max( FountainPulse / 40f * 25f, 2f );
			_nextFountain = now + Math.Max( mul * 0.5f, 0.045f );
			var nt = GetNeckTransform();
			var fwd = IsValveModel ? nt.Rotation.Forward : nt.Rotation.Up;
			float mul2 = MathF.Max( FountainPulse, 1f ) / 15f;
			float wave = MathF.Abs( MathF.Sin( 3f * now ) + MathF.Cos( 5f * now ) + MathF.Sin( 2f * now ) + 4f ) * 0.1f;
			var origin = nt.Position + fwd * (IsFemale ? 4f : 5f);
			if ( IsPointInWater( origin ) )
			{
				ZBloodSystem.SpawnBloodCloud( Scene, origin, fwd * (mul2 * 35f * wave) + Vector3.Random * 10f, 18f, 1.8f, inWater: true );
			}
			else
			{
				// Bright arterial jet (cl_main.lua:663: forward * 2 = mul2 * 300 * wave)
				ZBloodSystem.DripBlood( Scene, origin, fwd * (mul2 * 300f * wave) + nt.Rotation.Right * (15f * (MathF.Sin( now ) + MathF.Sin( 2f * now ))) + Vector3.Random * 3f, true, 1.3f, worldOnly: true );
				// Secondary dark venous spray droplet (cl_main.lua:664)
				ZBloodSystem.DripBlood( Scene, origin, Vector3.Up * 55f + Vector3.Random * (25f * mul2), false, 1.05f, worldOnly: true );
			}
		}

		// Continuous limb-amputation arterial fountains on freshly-killed corpses (exact cl_main.lua:909-977)
		if ( !Application.IsDedicatedServer && IsValveModel && FountainPulse > 0.05f && Blood > 100f
			&& (AmpLArm || AmpRArm || AmpLLeg || AmpRLeg) && now >= _nextLimbFountain )
		{
			_nextLimbFountain = now + 0.055f;
			float mul2 = MathF.Max( FountainPulse, 1f ) / 15f;
			float wave = MathF.Abs( MathF.Sin( 3f * now ) + MathF.Cos( 5f * now ) + MathF.Sin( 2f * now ) + 4f ) * 0.1f;
			void EmitStump( bool cond, string bone, Vector3 mPos, Vector3 fPos )
			{
				if ( !cond || !TryGetLiveBoneWorld( bone, out var bt ) ) return;
				var b = bt.WithScale( 1f );
				var origin = b.PointToWorld( IsFemale ? fPos : mPos );
				var dir = b.Rotation.Forward;
				if ( IsPointInWater( origin ) )
					ZBloodSystem.SpawnBloodCloud( Scene, origin, dir * (mul2 * 28f * wave) + Vector3.Random * 8f, 14f, 1.5f, inWater: true );
				else
					ZBloodSystem.DripBlood( Scene, origin, dir * (mul2 * 170f * wave) + Vector3.Random * 16f, true, 1.1f, worldOnly: true );
			}
			EmitStump( AmpLArm, "ValveBiped.Bip01_L_UpperArm", new Vector3( 11, 0, -1 ), new Vector3( 11, 0.5f, -0.5f ) );
			EmitStump( AmpRArm, "ValveBiped.Bip01_R_UpperArm", new Vector3( 11, 0.5f, 0.5f ), new Vector3( 11, 0.5f, 0.5f ) );
			EmitStump( AmpLLeg, "ValveBiped.Bip01_L_Thigh", new Vector3( 17.5f, 0, 0 ), new Vector3( 15.5f, 0, 0 ) );
			EmitStump( AmpRLeg, "ValveBiped.Bip01_R_Thigh", new Vector3( 17.5f, 0, 0 ), new Vector3( 15.5f, 0, 0 ) );
		}

		// Residual corpse bleed drips (driven visually on ALL clients from synced Blood/wounds!)
		bool canResidualBleed = Blood > 1800f && (BulletWounds > 0 || StabWounds > 0 || SlashWounds > 0 || HeadExploded);
		if ( !Application.IsDedicatedServer && canResidualBleed && now >= _nextClientDrip )
		{
			_nextClientDrip = now + (HeadExploded ? 0.35f : Game.Random.Float( 1.2f, 2.8f ));
			ZBloodSystem.DripBlood( Scene, GetCenter(), Vector3.Down * 40f, HeadExploded, worldOnly: true );
		}

		ZThrowableWeapon.UpdateAllLodgedFor( GameObject.Id );
		ZThrownMeleeProp.UpdateAllLodgedFor( GameObject.Id );

		Server_OnUpdate( now, dt, canResidualBleed );
	}
	public Vector3 GetCenter()
	{
		if ( Physics.IsValid() )
		{
			var mc = Physics.MassCenter;
			if ( ZFakeRagdoll.IsFinite( mc ) && mc != Vector3.Zero ) return mc;
		}
		if ( TryGetLiveBoneWorld( "ValveBiped.Bip01_Pelvis", out var pt ) || TryGetLiveBoneWorld( "pelvis", out pt ) )
			return pt.Position;
		return WorldPosition + Vector3.Up * 12f;
	}

	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}
	public static void ClearAll()
	{
		var snapshot = AllCorpses.ToArray();
		AllCorpses.Clear();
		foreach ( var c in snapshot )
		{
			if ( c.IsValid() ) c.GameObject.Destroy();
		}
		// Also sweep ActiveScene so corpses orphaned across C# hotloads are always cleaned up on round reset
		var activeScene = Game.ActiveScene;
		if ( activeScene.IsValid() )
		{
			foreach ( var c in activeScene.GetAllComponents<ZCorpse>().ToArray() )
			{
				if ( c.IsValid() ) c.GameObject.Destroy();
			}
		}
	}
}
