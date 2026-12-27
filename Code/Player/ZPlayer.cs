using Sandbox.Movement;
using Sandbox.Physics;

namespace ZCity;

/// <summary>
/// Master Z-City player entity (used by both human players and AI bots!).
/// Coordinates PlayerController, Organism, FakeRagdoll, Armor, Inventory, Weapons, Camera, Movement, Voice.
/// </summary>
public sealed partial class ZPlayer : Component, Component.IDamageable, Component.ICollisionListener, PlayerController.IEvents
{
	public static ZPlayer Local { get; private set; }

	private static readonly List<ZPlayer> _all = new();
	private static Scene _registryScene;

	public static IReadOnlyList<ZPlayer> All => GetAllInScene( Game.ActiveScene );

	public static IReadOnlyList<ZPlayer> GetAllInScene( Scene scene )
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
		foreach ( var p in scene.GetAllComponents<ZPlayer>() )
		{
			if ( p.IsValid() && p.Active )
				_all.Add( p );
		}
	}

	[Sync( SyncFlags.FromHost )] public Guid PlayerDataId { get; set; }
	[Sync( SyncFlags.FromHost )] public string RpName { get; set; } = "Alex Volkov";
	[Sync( SyncFlags.FromHost )] public string OutfitId { get; set; } = "civ_hoodie";
	[Sync( SyncFlags.FromHost )] public string CitizenModelKey { get; set; } = "Male 07";
	[Sync( SyncFlags.FromHost )] public string JacketKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string PantsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string BootsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public int FacemapIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public int GloveIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public string HatAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string FaceAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string BodyAccessory { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public int SlugcatVariant { get; set; }
	[Sync( SyncFlags.FromHost )] public int BandagedMask { get; set; }
	[Sync( SyncFlags.FromHost )] public int TourniquetMask { get; set; }
	[Sync( SyncFlags.FromHost )] public ZPlayerClassId PlayerClass { get; set; } = ZPlayerClassId.Default;
	[Sync( SyncFlags.FromHost )] public ZRole Role { get; set; } = ZRole.Innocent;
	[Sync( SyncFlags.FromHost )] public ZTeam Team { get; set; } = ZTeam.Innocent;
	[Sync( SyncFlags.FromHost )] public bool IsBot { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsFrozen { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 RoundSpawnPosition { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsNoclip { get; set; }
	[Sync( SyncFlags.FromHost )] public bool FlashlightOn { get; set; }
	[Sync( SyncFlags.FromHost )] public bool DisguisedAsTraitor { get; set; }
	[Sync( SyncFlags.FromHost )] public int ClothingRevision { get; set; }
	[Sync( SyncFlags.FromHost )] public Angles SyncedEyeAngles { get; set; }
	[Sync( SyncFlags.FromHost )] public float LeanAmount { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsAiming { get; set; }
	private bool _predictedLocalAiming;
	public bool EffectiveAiming => (!Networking.IsHost && IsLocalHuman) ? _predictedLocalAiming : IsAiming;
	[Sync( SyncFlags.FromHost )] public bool IsCrouching { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsSprintingInput { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SyncedOnGround { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool SyncedSwimming { get; set; }
	[Sync( SyncFlags.FromHost )] public int WeaponPosture { get; set; }
	[Sync( SyncFlags.FromHost )] public float SyncedLookX { get; set; }
	[Sync( SyncFlags.FromHost )] public float SyncedLookY { get; set; }
	[Sync( SyncFlags.FromHost )] public float LegKickUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsRestingBipod { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 RestPosition { get; set; }
	[Sync( SyncFlags.FromHost )] public Angles RestAngles { get; set; }

	// Compact inputs: written locally by the owner (zero-latency prediction) and by the host from the unified
	// input packet, then replicated host -> proxies only when the host copy actually changes (no owner -> all sync spam).
	[Sync( SyncFlags.FromHost )] public uint SyncedInputBitsNet { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 SyncedMoveInputNet { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 SyncedVelocityNet { get; set; }
	private uint _localInputBits;
	private Vector3 _localNetMove;
	private Vector3 _localVelocitySync;
	private bool UseSyncedInput => IsProxy && !Networking.IsHost;

	public Vector3 NetInputMove
	{
		get => UseSyncedInput ? SyncedMoveInputNet : _localNetMove;
		set { _localNetMove = value; if ( Networking.IsHost ) SyncedMoveInputNet = value; }
	}
	public Vector3 SyncedVelocity
	{
		get => UseSyncedInput ? SyncedVelocityNet : _localVelocitySync;
		set { _localVelocitySync = value; if ( Networking.IsHost ) SyncedVelocityNet = value; }
	}
	private bool GetInputBit( int bit ) => ((UseSyncedInput ? SyncedInputBitsNet : _localInputBits) & (1u << bit)) != 0;
	private void SetInputBit( int bit, bool v )
	{
		uint mask = 1u << bit;
		if ( v ) _localInputBits |= mask; else _localInputBits &= ~mask;
		if ( Networking.IsHost ) SyncedInputBitsNet = _localInputBits;
	}
	public bool NetInputAttack1 { get => GetInputBit( 0 ); set => SetInputBit( 0, value ); }
	public bool NetInputAttack2 { get => GetInputBit( 1 ); set => SetInputBit( 1, value ); }
	public bool NetInputUse { get => GetInputBit( 2 ); set => SetInputBit( 2, value ); }
	public bool NetInputRun { get => GetInputBit( 3 ); set => SetInputBit( 3, value ); }
	public bool NetInputWalk { get => GetInputBit( 4 ); set => SetInputBit( 4, value ); }
	public bool NetInputDuck { get => GetInputBit( 5 ); set => SetInputBit( 5, value ); }
	public bool NetInputJump { get => GetInputBit( 6 ); set => SetInputBit( 6, value ); }
	public bool NetInputReload { get => GetInputBit( 7 ); set => SetInputBit( 7, value ); }
	public uint NetInputButtons
	{
		get => UseSyncedInput ? SyncedInputBitsNet : _localInputBits;
		set { _localInputBits = value; if ( Networking.IsHost ) SyncedInputBitsNet = value; }
	}

	// Unified client -> host input packet state (replaces per-system eye/lean/look/foley/loco RPCs + 10 synced fields)
	private int _inputPacketSeq;
	private float _lastInputPacketTime = -10f;
	private bool _hasSentInputOnce;
	private uint _lastSentInputButtons;
	private Vector3 _lastSentInputMove;
	private Vector3 _lastSentInputVel;
	private float _lastSentInputLean;
	private float _lastSentInputLookX;
	private float _lastSentInputLookY;
	private bool _pendingLeanFoley;
	private bool _pendingLeanFoleyDir;
	private bool _inputLocoDirty = true;
	private bool _pendingLocoDuck;
	private bool _pendingLocoGround = true;
	private bool _pendingLocoSwim;
	private bool _pendingLocoClimb;
	private float _pendingLandFallSpeed;
	private bool _forceInputFlush;

	// Immediately ships a fresh input packet on the next flush (used on shot click so the host fires with exact click-time aim)
	public void ForceInputFlush() => _forceInputFlush = true;

	public PlayerController Controller { get; private set; }
	public MoveModeSwim SwimMode { get; private set; }
	public SkinnedModelRenderer BodyRenderer { get; private set; }
	public SkinnedModelRenderer GModBodyRenderer { get; private set; }
	public ZValveBipedRetarget Retarget { get; private set; }
	public SkinnedModelRenderer BandageRenderer { get; private set; }
	public SkinnedModelRenderer TeamBandRenderer { get; private set; }
	public bool IsFemaleModel { get; private set; }
	public bool HasGModBody => Retarget.IsValid() && Retarget.HasActiveTarget;
	public SkinnedModelRenderer ActiveVisualRenderer => (Fake?.IsFaked == true && Fake.RagdollRenderer.IsValid())
		? Fake.RagdollRenderer
		: (HasGModBody ? GModBodyRenderer : BodyRenderer);
	public ZOrganism Organism { get; private set; }
	public ZFakeRagdoll Fake { get; private set; }
	public ZArmorManager Armor { get; private set; }
	public ZInventory Inventory { get; private set; }
	public ZWeaponController Weapons { get; private set; }
	public ZPlayerVoice PlayerVoice { get; private set; }
	public ZBotController Bot { get; private set; }
	public SpotLight Flashlight { get; private set; }

	private ZPlayerData _cachedData;
	public ZPlayerData PlayerData
	{
		get
		{
			if ( _cachedData.IsValid() ) return _cachedData;
			if ( PlayerDataId != Guid.Empty && Scene.IsValid() )
				_cachedData = Scene.Directory.FindByGuid( PlayerDataId )?.GetComponent<ZPlayerData>();
			return _cachedData;
		}
		set
		{
			_cachedData = value;
			PlayerDataId = value.IsValid() ? value.GameObject.Id : Guid.Empty;
		}
	}

	public bool IsLocalHuman => !IsBot && !IsProxy && Network.Owner == Connection.Local;

	private static int _autoOpenedBuyRound = -1;
	private static int _autoOpenedBuyIntroNonce = -1;
	private bool _consumedBuyKeyThisTick;

	public bool IsInBuyZone( ZGameManager gm = null )
	{
		gm ??= ZGameManager.Current.IsValid() ? ZGameManager.Current : null;
		if ( gm is null || gm.ModeId is not (ZGameModeId.TDM or ZGameModeId.CStrike) ) return false;
		if ( gm.State == ZRoundState.Preparing ) return true;
		if ( gm.State != ZRoundState.Active ) return false;
		var diff = WorldPosition - RoundSpawnPosition;
		return diff.WithZ( 0f ).Length <= ZGameManager.BuyZoneRadius && MathF.Abs( diff.z ) <= 220f;
	}

	public float BuyZoneDistanceMeters => (WorldPosition - RoundSpawnPosition).WithZ( 0f ).Length / 52.5f;

	private int _appliedClothingRev = -1;
	private int _appliedGModGen = -1;
	private int _appliedRebuildNonce;
	private string _appliedCitizenKey;
	private string _appliedJacketKey;
	private string _appliedPantsKey;
	private string _appliedBootsKey;
	private int _appliedFacemap = -1;
	private int _appliedGloves = -1;
	private string _appliedHatAcc;
	private string _appliedFaceAcc;
	private string _appliedBodyAcc;
	private string _appliedOutfitId;
	private ZPlayerClassId _appliedPlayerClass = (ZPlayerClassId)(-1);
	private int _appliedSlugVar = -1;
	private bool _appliedDisguised;
	private Color _appliedPlayerColor;
	private string _appliedArmorHead;
	private string _appliedArmorFace;
	private string _appliedArmorEyes;
	private string _appliedArmorEars;
	private string _appliedArmorTorso;
	private string _appliedArmorBackpack;
	private bool _materialsRetryPending;
	private int _materialsRetryCount;
	private float _nextMaterialsRetryAt;
	private bool _hadGModSceneModel;
	private int _appliedBandageMask = -1;
	private int _appliedTourniquetMask = -1;
	private int _appliedAmputationMask = -1;
	private float _breathPhase;
	internal readonly struct ZArmorFit
	{
		public readonly string Bone;
		public readonly Vector3 Offset;
		public readonly Angles Rot;
		public readonly float Scale;
		public readonly string MatOverride;
		public readonly bool NoRenderFp;
		public readonly bool UseValveLocal;
		public readonly Vector3 FemDelta;

		public ZArmorFit( string bone, Vector3 offset, Angles rot, float scale, string matOverride, bool noRenderFp, bool useValveLocal, Vector3 femDelta )
		{
			Bone = bone;
			Offset = offset;
			Rot = rot;
			Scale = scale;
			MatOverride = matOverride;
			NoRenderFp = noRenderFp;
			UseValveLocal = useValveLocal;
			FemDelta = femDelta;
		}
	}

	private readonly List<(GameObject Go, SkinnedModelRenderer Smr, ModelRenderer Mr, bool IsBoneMerge, ZArmorFit Fit)> _armorProps = new();
	private readonly List<(GameObject Go, SkinnedModelRenderer Smr, ModelRenderer Mr, ZAccessoryDef Def)> _accProps = new();
	private readonly List<(GameObject Go, ModelRenderer Mr, string Bone, Vector3 Pos, Angles Ang, float Scale)> _tourniquetProps = new();
	private readonly List<(GameObject Go, ModelRenderer Mr, string Bone, Vector3 Pos, Angles Ang, float Scale)> _stumpProps = new();
	private GameObject _handcuffsProp;
	private ModelRenderer _handcuffsMr;
	private float _nextHoverUpdateAt;
	private static readonly Dictionary<Model, bool> _valveBonesModelCache = new();
	private float _nvgFlipRot = 25f;
	private float _nvgFlipLastTime = -1f;
	private Transform[] _bmWorldBuf;
	private bool[] _bmHasBuf;
	private float _nextKickTime;
	private float _airborneFallSpeed;
	private bool _localPrimaryHeld;
	private bool _localSecondaryHeld;
	private bool _radialDismissedWhileHeld;
	private float _wheelGraceUntil;
	private bool _wasChatOpen;
	private bool _wasOtrubUi;
	private float _chatClosedAt = -10f;
	private bool _suppressAttack1UntilRelease;
	private bool _suppressAttack2UntilRelease;
	private float _selectorConfirmGuardUntil;
	private int _selectorPreviewInvRev = -1;
	private string _selectorPreviewWeaponId = "";
	private float _nextDropAmmoTime;
	private float _nextDrumSpinTime;

	// Local UI state for interaction & looting
	public static string CurrentInteractHint { get; set; } = "";
	public static string CurrentTargetName { get; set; } = "";
	public static Color CurrentTargetColor { get; set; } = Color.White;
	public static float CurrentTargetAlpha { get; set; } = 1f;
	public static bool RadialMenuOpen { get; set; }
	public static bool RadialSubmenuPinned { get; set; }
	public static bool InventoryMenuOpen { get; set; }
	public static bool LootMenuOpen { get; set; }
	public static bool LootingIsBody { get; set; }
	public static bool GameMenuOpen { get; set; }
	public static bool BuyMenuOpen { get; set; }
	public static bool ChatInputOpen { get; set; }
	public static bool RoundEndMenuOpen { get; set; }
	public static int SelectorPreviewIndex { get; set; } = -1;
	public static bool SelectorPreviewActive => SelectorPreviewIndex >= 0 && Time.Now < ZWeaponController.SelectorShowUntil && !ZConVars.FastSwitch;
	public static GameObject LootingTarget { get; set; }
	public static List<ZLootItem> LootingItems { get; set; } = new();
	public static string LootingTitle { get; set; } = "";
	public static ZBombEntity ActiveBombKeypad { get; set; }
	public static float RoleIntroUntil { get; set; }
	public static ZRole RoleIntroRole { get; set; }
	public static ZTraitorSubRole RoleIntroSub { get; set; }
	public static ZProfession RoleIntroProf { get; set; }
	public static ZGameModeId RoleIntroMode { get; set; } = ZGameModeId.Homicide;
	public static ZHomicideSubMode RoleIntroHomicideSub { get; set; } = ZHomicideSubMode.Standard;
	public static ZDefenseSubMode RoleIntroDefenseSub { get; set; } = ZDefenseSubMode.Standard;
	public static int RoleIntroCStrikeRound { get; set; }
	public static int RoleIntroNonce { get; set; }
	public static string RoleIntroWords { get; set; } = "";
	public static string RoleIntroModeTitle { get; set; } = "";
	private static SoundHandle _activeRoleIntroSound;
	private static int _roleIntroSoundGen;

	public static void StopRoleIntroAudio( float fade = 0.15f )
	{
		_roleIntroSoundGen++;
		try
		{
			if ( _activeRoleIntroSound.IsValid() )
				_activeRoleIntroSound.Stop( fade );
		}
		catch { }
		_activeRoleIntroSound = null;
	}

	public static void ClearRoleIntro( bool stopAudio = true )
	{
		if ( stopAudio ) StopRoleIntroAudio( 0.15f );
		RoleIntroUntil = 0f;
	}
	public static bool TraitorPanelOpen { get; set; }
	public static bool RtvMenuOpen { get; set; }
	public static bool DebugForceRadial { get; set; }
	public static float GunOriginX { get; set; }
	public static float GunOriginY { get; set; }
	public static float GunOriginZ { get; set; }
	public static string AbilityPrompt { get; set; } = "";
	public static float AbilityProgress { get; set; }
	public static float FearBlackoutUntil { get; set; }
	public static float OtrubKillHoldProgress { get; private set; }
	private float _otrubKillHold;
	private bool _otrubKillSent;
	private float _abilityHold;
	private float _nextAbilityRpc;
	private float _nextTakeLootTime;
	private Guid _hostLootingTargetId;

	/// <summary>Any cursor-capturing menu (blocks camera look, firing, and wheel hotbar).</summary>
	public static bool CursorMenuOpen => RadialMenuOpen || InventoryMenuOpen || LootMenuOpen || GameMenuOpen || BuyMenuOpen || ChatInputOpen || ActiveBombKeypad.IsValid() || RtvMenuOpen || RoundEndMenuOpen;

	/// <summary>Keyboard-modal overlays that also suppress WASD movement (Radial &amp; Inventory/Loot intentionally keep WASD active per cl_hud.lua:238 / sh_inventory.lua:143).</summary>
	public static bool KeyboardModalOpen => GameMenuOpen || BuyMenuOpen || ChatInputOpen || ActiveBombKeypad.IsValid() || RtvMenuOpen;

	public static bool AnyMenuOpen => CursorMenuOpen;

	private static bool _localSuppressMouseOnClose;

	/// <summary>Suppresses LMB/RMB weapon triggers until released (prevents stray shots after closing cursor menus).</summary>
	public static void SuppressMouseUntilRelease()
	{
		_localSuppressMouseOnClose = true;
		if ( Local.IsValid() )
		{
			Local._suppressAttack1UntilRelease = true;
			Local._suppressAttack2UntilRelease = true;
		}
	}

	/// <summary>Dismisses the Q-menu radial wheel and latches it closed until the RadialMenu key is released.</summary>
	public static void DismissRadialMenu()
	{
		RadialMenuOpen = false;
		RadialSubmenuPinned = false;
		if ( Local.IsValid() )
			Local._radialDismissedWhileHeld = true;
		SuppressMouseUntilRelease();
	}

	// 0f controller durations eliminate PlayerController.UpdateDuckInput's dead-wait freeze while keeping CanUnduck() headroom checks;
	// ZPlayer.Camera._duckFraction drives the single 0.18s duck / 0.20s unduck SmoothStep transition (no double-stacking).
	public const float CrouchDuckDuration = 0f;
	public const float CrouchUnduckDuration = 0f;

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
		Controller = GetComponent<PlayerController>();
		SwimMode = GetComponent<MoveModeSwim>();
		if ( GetComponent<MoveModeWalk>() is { } walkMode )
		{
			walkMode.Friction = 8f;
			walkMode.StopSpeed = 10f;
			walkMode.GroundAcceleration = 10f;
		}
		_sprintExhausted = false;
		_hostLootingTargetId = Guid.Empty;
		BodyRenderer = GameObject.Children.FirstOrDefault( c => c.Name == "Body" )?.GetComponent<SkinnedModelRenderer>( true ) ?? Controller?.Renderer;
		GModBodyRenderer = GameObject.Children.FirstOrDefault( c => c.Name == "GModBody" )?.GetComponent<SkinnedModelRenderer>( true );
		if ( !GModBodyRenderer.IsValid() )
		{
			var gmodGo = new GameObject( true, "GModBody" );
			gmodGo.Parent = GameObject;
			gmodGo.NetworkMode = NetworkMode.Never;
			gmodGo.Tags.Add( "playerbody" );
			GModBodyRenderer = gmodGo.AddComponent<SkinnedModelRenderer>();
			GModBodyRenderer.UseAnimGraph = false;
			GModBodyRenderer.CreateBoneObjects = false;
			GModBodyRenderer.Enabled = false;
		}
		Retarget = GetComponent<ZValveBipedRetarget>();
		if ( Retarget.IsValid() && BodyRenderer.IsValid() && GModBodyRenderer.IsValid() )
		{
			Retarget.Driver = BodyRenderer;
			Retarget.Target = GModBodyRenderer;
		}
		Organism = GetComponent<ZOrganism>();
		Fake = GetComponent<ZFakeRagdoll>();
		Armor = GetComponent<ZArmorManager>();
		Inventory = GetComponent<ZInventory>();
		Weapons = GetComponent<ZWeaponController>();
		PlayerVoice = GetComponent<ZPlayerVoice>();
		Bot = GetComponent<ZBotController>();
		Flashlight = GameObject.Children.FirstOrDefault( c => c.Name == "Flashlight" )?.GetComponent<SpotLight>( true );
		if ( Flashlight.IsValid() ) Flashlight.Shadows = IsLocalHuman;
		if ( Networking.IsHost ) _hostSpawnedAt = Time.Now;

		if ( IsLocalHuman )
		{
			Local = this;
			_eyeAngles = SyncedEyeAngles;
			_prevSlipEyeAngles = _eyeAngles;
			_currentSpeed = ZConVars.MoveWalkSpeed;
			_moveSpeed = ZConVars.MoveRunSpeed;
			_hasMoveSpeed = false;
			_localPrimaryHeld = false;
			_localSecondaryHeld = false;
			_radialDismissedWhileHeld = false;
			_wheelGraceUntil = 0f;
			_wasChatOpen = false;
			_chatClosedAt = -10f;
			_suppressAttack1UntilRelease = false;
			_suppressAttack2UntilRelease = false;
			_selectorConfirmGuardUntil = 0f;
			if ( Controller.IsValid() )
				Controller.EyeAngles = _eyeAngles;
			RadialMenuOpen = RadialSubmenuPinned = InventoryMenuOpen = LootMenuOpen = GameMenuOpen = BuyMenuOpen = ChatInputOpen = TraitorPanelOpen = RtvMenuOpen = RoundEndMenuOpen = false;
			if ( !ZGameManager.IsAdminUiAllowed() ) DebugForceRadial = false;
			SelectorPreviewIndex = -1;
			LootingIsBody = false;
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
			ActiveBombKeypad = null;
			CurrentInteractHint = "";
			CurrentTargetName = "";
			CurrentTargetAlpha = 1f;
			AbilityPrompt = "";
			AbilityProgress = 0f;
			FearBlackoutUntil = 0f;
			ZNotify.Clear();
			// Load saved local appearance & experience from FileSystem.Data on spawn (only if user has saved appearance & server isn't forcing random)
			if ( !ZConVars.AppearanceForceRandom && FileSystem.Data.FileExists( "zcity/appearance.json" ) )
			{
				var saved = ZAppearanceDatabase.LoadLocalAppearance();
				if ( saved is not null && !string.IsNullOrEmpty( saved.CitizenModelKey ) )
				{
					ApplySavedAppearanceRpc( saved.CitizenModelKey, saved.JacketKey, saved.PantsKey, saved.BootsKey, saved.FacemapIndex, saved.GloveIndex, saved.HatAccessory ?? "", saved.FaceAccessory ?? "", saved.BodyAccessory ?? "", saved.RpName ?? "" );
					ApplySavedColorRpc( saved.ColorR, saved.ColorG, saved.ColorB );
				}
			}
			var savedXp = ZAppearanceDatabase.LoadLocalExperience();
			if ( savedXp is not null && (savedXp.Experience > 0 || savedXp.Kills > 0 || savedXp.Deaths > 0) )
				PlayerData?.ApplySavedExperienceRpc( savedXp.Experience, savedXp.Skill, savedXp.Kills, savedXp.Deaths, savedXp.Suicides );
		}
		else if ( Controller.IsValid() && IsBot )
		{
			_prevSlipEyeAngles = SyncedEyeAngles;
			Controller.UseInputControls = false;
			Controller.UseLookControls = false;
		}

		RebuildClothing();
	}

	protected override void OnDestroy()
	{
		_all.Remove( this );
		if ( LootingTarget == GameObject )
		{
			LootMenuOpen = false;
			LootingIsBody = false;
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
		}
		if ( Local == this )
		{
			Local = null;
			SelectorPreviewIndex = -1;
			LootMenuOpen = false;
			LootingIsBody = false;
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
			ActiveBombKeypad = null;
			CurrentInteractHint = "";
			CurrentTargetName = "";
			CurrentTargetAlpha = 1f;
			AbilityPrompt = "";
			AbilityProgress = 0f;
			RadialMenuOpen = false;
			RadialSubmenuPinned = false;
			InventoryMenuOpen = false;
			GameMenuOpen = false;
			BuyMenuOpen = false;
			ChatInputOpen = false;
			TraitorPanelOpen = false;
			RtvMenuOpen = false;
			RoundEndMenuOpen = false;
			FearBlackoutUntil = 0f;
			var sl = Scene?.Camera?.GameObject?.GetComponent<SpotLight>( true );
			if ( sl.IsValid() ) sl.Enabled = false;
		}
		if ( _handcuffsProp.IsValid() ) { _handcuffsProp.Destroy(); _handcuffsProp = null; }
		if ( Networking.IsHost && Fake.IsValid() ) Fake.ForceDestroyRagdoll();
		if ( Networking.IsHost && PlayerData.IsValid() && PlayerData.ActivePlayer == this )
			PlayerData.ActivePlayer = null;
	}

	public static (string Path, bool IsClassModel, bool IsFemale) ResolvePlayerModelPath( ZPlayerClassId cls, int slugVar, string citizenKey, bool disguised )
	{
		if ( disguised )
			return ("mount://gmod/models/player/urban.mdl.vmdl", true, false);
		switch ( cls )
		{
			case ZPlayerClassId.Combine: return ("mount://gmod/models/player/combine_soldier.mdl.vmdl", true, false);
			case ZPlayerClassId.Metrocop: return ("mount://gmod/models/player/police.mdl.vmdl", true, false);
			case ZPlayerClassId.SWAT: return ("mount://gmod/models/player/swat.mdl.vmdl", true, false);
			case ZPlayerClassId.NationalGuard: return ("mount://gmod/models/player/ct_gsg9.mdl.vmdl", true, false);
			case ZPlayerClassId.CommanderForces: return ("mount://gmod/models/player/ct_sas.mdl.vmdl", true, false);
			case ZPlayerClassId.Terrorist: return ("mount://gmod/models/player/phoenix.mdl.vmdl", true, false);
			case ZPlayerClassId.Bloodz: return ("mount://gmod/models/gang_ballas/gang_ballas_1.mdl.vmdl", true, false);
			case ZPlayerClassId.Groove: return ("mount://gmod/models/gang_groove/gang_1.mdl.vmdl", true, false);
			case ZPlayerClassId.Gordon: return ("mount://gmod/models/gfreakman/gordonf_highpoly.mdl.vmdl", true, false);
			case ZPlayerClassId.HeadcrabZombie: return ("mount://gmod/models/player/zombie_classic.mdl.vmdl", true, false);
			case ZPlayerClassId.Furry: return ("mount://gmod/models/eradium/protogen_player.mdl.vmdl", true, false);
			case ZPlayerClassId.Slugcat:
				return (ZGModCatalog.SlugcatModels[Math.Clamp( slugVar, 0, ZGModCatalog.SlugcatModels.Length - 1 )], true, false);
			default:
				var cit = ZGModCatalog.FindCitizen( citizenKey );
				return (cit.Model, false, cit.IsFemale);
		}
	}

	public static string MapJacketToOutfitId( string jacketKey )
	{
		if ( string.IsNullOrEmpty( jacketKey ) ) return "civ_hoodie";
		return jacketKey.Trim().ToLowerInvariant() switch
		{
			"formal" => "civ_suit",
			"plaid" => "civ_flannel",
			"casual" or "young" => "civ_polo",
			"cold" => "civ_winter",
			"sweater" or "sweater_xmas" => "civ_bomber",
			"striped" => "civ_track",
			"worker" => "civ_leather",
			_ => "civ_hoodie"
		};
	}

	public static string ResolveFallbackValveModelPath( string canonical, bool isFemale )
	{
		if ( !string.IsNullOrEmpty( canonical ) )
		{
			string r = ZGModContent.ResolvePath( canonical );
			if ( !string.IsNullOrEmpty( r ) ) return r;
			if ( canonical.Contains( "/player/", StringComparison.OrdinalIgnoreCase ) )
			{
				r = ZGModContent.ResolvePath( canonical.Replace( "mount://gmod/", "mount://css/" ) );
				if ( !string.IsNullOrEmpty( r ) ) return r;
			}
		}

		// Try Z-City Workshop default citizen model first
		string zDef = ZGModContent.ResolvePath( isFemale ? "mount://gmod/models/zcity/f/female_01.mdl.vmdl" : "mount://gmod/models/zcity/m/male_07.mdl.vmdl" )
			?? ZGModContent.ResolvePath( "mount://gmod/models/zcity/m/male_07.mdl.vmdl" );
		if ( !string.IsNullOrEmpty( zDef ) ) return zDef;

		// Stock GMod / HL2 / CS:S ValveBiped fallback for clients without Z-City Workshop appearance addons
		string fileName = null;
		if ( !string.IsNullOrEmpty( canonical ) )
		{
			int slash = canonical.LastIndexOf( '/' );
			if ( slash >= 0 && slash + 1 < canonical.Length )
				fileName = canonical[(slash + 1)..];
		}
		if ( !string.IsNullOrEmpty( fileName ) && (fileName.StartsWith( "male_", StringComparison.OrdinalIgnoreCase ) || fileName.StartsWith( "female_", StringComparison.OrdinalIgnoreCase )) )
		{
			string stock = ZGModContent.ResolvePath( $"mount://gmod/models/player/group01/{fileName}" )
				?? ZGModContent.ResolvePath( $"mount://gmod/models/player/group03/{fileName}" )
				?? ZGModContent.ResolvePath( $"mount://hl2/models/humans/group01/{fileName}" );
			if ( !string.IsNullOrEmpty( stock ) ) return stock;
		}
		string defName = isFemale ? "female_01.mdl.vmdl" : "male_07.mdl.vmdl";
		return ZGModContent.ResolvePath( $"mount://gmod/models/player/group01/{defName}" )
			?? ZGModContent.ResolvePath( "mount://gmod/models/player/group01/male_07.mdl.vmdl" )
			?? ZGModContent.ResolvePath( $"mount://hl2/models/humans/group01/{defName}" )
			?? ZGModContent.ResolvePath( "mount://hl2/models/humans/group01/male_07.mdl.vmdl" )
			?? ZGModContent.ResolvePath( "mount://css/models/player/ct_urban.mdl.vmdl" );
	}

	public static Color ClampCitizenTint( Color c )
	{
		// standard.shader multiplies VertexTint (ModelRenderer.Tint) in linear space while UI swatches are sRGB
		static float ToLinearTint( float v, float fallback )
		{
			float srgb = float.IsFinite( v ) ? Math.Clamp( v, 0.08f, 1.0f ) : fallback;
			return Math.Clamp( MathF.Pow( srgb, 2.0f ), 0.025f, 1.0f );
		}
		return new Color( ToLinearTint( c.r, 0.72f ), ToLinearTint( c.g, 0.12f ), ToLinearTint( c.b, 0.12f ), 1f );
	}

	private static int MapJacketToTorsoChoice( string key, int maxChoices )
	{
		string k = (key ?? "normal").ToLowerInvariant();
		int idx = k switch
		{
			"normal" => 0,
			"formal" => 1,
			"plaid" => 2,
			"striped" => 3,
			"young" => 4,
			"cold" => 5,
			"casual" => 6,
			"sweater" or "sweater_xmas" => 7,
			"worker" => 8,
			_ => 0
		};
		return Math.Clamp( idx, 0, Math.Max( 0, maxChoices - 1 ) );
	}

	private static int MapPantsToLegsChoice( string key, int maxChoices )
	{
		string k = (key ?? "normal").ToLowerInvariant();
		int idx = k switch
		{
			"normal" or "casual" => 0,
			"formal" or "young" => 1,
			"cold" or "sweater" or "sweater_xmas" => 2,
			"worker" or "plaid" => 3,
			"striped" => 4,
			_ => 0
		};
		return Math.Clamp( idx, 0, Math.Max( 0, maxChoices - 1 ) );
	}

	private static int MapBootsToShoesChoice( string key, int maxChoices )
	{
		string k = (key ?? "normal").ToLowerInvariant();
		int idx = k switch
		{
			"normal" or "worker" => 0,
			"casual" or "plaid" => 1,
			"young" or "striped" => 2,
			"formal" => 3,
			"cold" => 4,
			"sweater" or "sweater_xmas" => 5,
			_ => 0
		};
		return Math.Clamp( idx, 0, Math.Max( 0, maxChoices - 1 ) );
	}

	private static string MapFemalePantsVariant( string key )
	{
		string k = (key ?? "normal").ToLowerInvariant();
		return k switch
		{
			"formal" or "striped" => "zcity_pack/materials/ec5_hq/f_pants_dark.vmat",
			"cold" or "sweater" or "sweater_xmas" => "zcity_pack/materials/ec5_hq/f_pants_black.vmat",
			"plaid" or "worker" => "zcity_pack/materials/ec5_hq/f_pants_khaki.vmat",
			_ => null
		};
	}

	public static bool ApplyCitizenMaterials( SkinnedModelRenderer vis, string citizenKey, string jacket, string pants, string boots, int facemap, int gloves, bool isClassModel, ZPlayerClassId cls, int slugVar, Color? playerColor = null )
	{
		if ( !vis.IsValid() || vis.Model is null ) return false;
		Color targetTint = isClassModel
			? (cls == ZPlayerClassId.Slugcat
				? ZGModCatalog.SlugcatColors[Math.Clamp( slugVar, 0, ZGModCatalog.SlugcatColors.Length - 1 )]
				: Color.White)
			: (playerColor.HasValue ? ClampCitizenTint( playerColor.Value ) : Color.White);
		vis.Tint = targetTint;
		int matCount = vis.Materials.Count;
		// Clear stale material overrides before re-applying (fixes facemap reset to 0 & class model switches)
		for ( int mi = 0; mi < matCount; mi++ )
			vis.Materials.SetOverride( mi, null );
		if ( isClassModel )
		{
			vis.Materials.Apply();
			ZGModContent.FixMissingMaterials( vis, false );
			vis.Tint = targetTint;
			ZGModContent.ResetBodyGroups( vis );
			return matCount > 0;
		}

		var cit = ZGModCatalog.FindCitizen( citizenKey );

		// Detect upgraded modular high-poly Z-City citizen models (TORSO / LEGS / SHOES / HANDS bodygroups)
		int torsoChoices = 0, legsChoices = 0, shoesChoices = 0;
		var parts = vis.Model.Parts?.All;
		if ( parts is not null )
		{
			foreach ( var part in parts )
			{
				if ( string.Equals( part.Name, "TORSO", StringComparison.OrdinalIgnoreCase ) ) torsoChoices = part.Choices?.Count ?? 0;
				else if ( string.Equals( part.Name, "LEGS", StringComparison.OrdinalIgnoreCase ) ) legsChoices = part.Choices?.Count ?? 0;
				else if ( string.Equals( part.Name, "SHOES", StringComparison.OrdinalIgnoreCase ) ) shoesChoices = part.Choices?.Count ?? 0;
			}
		}
		if ( torsoChoices > 0 )
		{
			ZGModContent.ResetBodyGroups( vis );
			vis.SetBodyGroup( "TORSO", MapJacketToTorsoChoice( jacket, torsoChoices ) );
			if ( legsChoices > 1 )
				vis.SetBodyGroup( "LEGS", MapPantsToLegsChoice( pants, legsChoices ) );
			if ( shoesChoices > 0 )
				vis.SetBodyGroup( "SHOES", MapBootsToShoesChoice( boots, shoesChoices ) );
			vis.SetBodyGroup( "HANDS", Math.Clamp( gloves, 0, 10 ) );

			if ( matCount <= 0 ) return false;

			Material mfHq = facemap > 0 ? ZGModContent.ResolveMaterial( ZGModCatalog.GetFacemapMaterial( cit.FaceStem, facemap ) ) : null;
			string femPantsPath = cit.IsFemale ? MapFemalePantsVariant( pants ) : null;
			Material femPantsMat = !string.IsNullOrEmpty( femPantsPath ) ? Material.Load( femPantsPath ) : null;

			bool allHqResolved = true;
			for ( int mi = 0; mi < matCount; mi++ )
			{
				var orig = vis.Materials.GetOriginal( mi );
				var mn = orig?.Name ?? "";
				if ( facemap > 0 && (mn.Contains( "facemap", StringComparison.OrdinalIgnoreCase ) || mn.Contains( "cylmap", StringComparison.OrdinalIgnoreCase )) )
				{
					if ( mfHq is not null ) vis.Materials.SetOverride( mi, mfHq );
					else allHqResolved = false;
				}
				else if ( femPantsMat is not null && mn.Contains( "f_pants_jeans", StringComparison.OrdinalIgnoreCase ) )
				{
					vis.Materials.SetOverride( mi, femPantsMat );
				}
			}
			vis.Materials.Apply();
			vis.Tint = targetTint;
			return allHqResolved;
		}

		if ( matCount <= 0 )
		{
			ZGModContent.ResetBodyGroups( vis );
			vis.SetBodyGroup( "HANDS", Math.Clamp( gloves, 0, 10 ) );
			return false;
		}

		var mj = ZGModContent.ResolveMaterial( ZGModCatalog.GetClothesMaterial( cit.IsFemale, jacket ) );
		var mp = ZGModContent.ResolveMaterial( ZGModCatalog.GetClothesMaterial( cit.IsFemale, pants ) );
		var mb = ZGModContent.ResolveMaterial( ZGModCatalog.GetClothesMaterial( cit.IsFemale, boots ) );
		var mh = ZGModContent.ResolveMaterial( ZGModCatalog.GetClothesMaterial( cit.IsFemale, "normal" ) );
		Material mf = null;
		if ( facemap > 0 )
			mf = ZGModContent.ResolveMaterial( ZGModCatalog.GetFacemapMaterial( cit.FaceStem, facemap ) );

		bool anyZCitySlot = false;
		bool allResolved = true;
		for ( int mi = 0; mi < matCount; mi++ )
		{
			var orig = vis.Materials.GetOriginal( mi );
			var mn = orig?.Name ?? "";
			if ( mn.Contains( "players_sheet", StringComparison.OrdinalIgnoreCase ) )
			{
				anyZCitySlot = true;
				if ( mj is not null ) vis.Materials.SetOverride( mi, mj );
				else allResolved = false;
			}
			else if ( mn.Contains( "gloves/pants", StringComparison.OrdinalIgnoreCase ) )
			{
				anyZCitySlot = true;
				if ( mp is not null ) vis.Materials.SetOverride( mi, mp );
				else allResolved = false;
			}
			else if ( mn.Contains( "gloves/cross", StringComparison.OrdinalIgnoreCase ) )
			{
				anyZCitySlot = true;
				if ( mb is not null ) vis.Materials.SetOverride( mi, mb );
				else allResolved = false;
			}
			else if ( mn.Contains( "gloves/hands", StringComparison.OrdinalIgnoreCase ) )
			{
				anyZCitySlot = true;
				if ( mh is not null ) vis.Materials.SetOverride( mi, mh );
				else allResolved = false;
			}
			else if ( facemap > 0 && (mn.Contains( "facemap", StringComparison.OrdinalIgnoreCase ) || mn.Contains( "cylmap", StringComparison.OrdinalIgnoreCase )) )
			{
				if ( mf is not null ) vis.Materials.SetOverride( mi, mf );
				else allResolved = false;
			}
		}
		vis.Materials.Apply();
		if ( !anyZCitySlot )
			ZGModContent.FixMissingMaterials( vis, false );
		vis.Tint = targetTint;
		ZGModContent.ResetBodyGroups( vis );
		vis.SetBodyGroup( "HANDS", Math.Clamp( gloves, 0, 10 ) );
		return !anyZCitySlot || allResolved;
	}

	public static void CopyAppearanceOverrides( SkinnedModelRenderer src, SkinnedModelRenderer dst )
	{
		if ( !src.IsValid() || !dst.IsValid() ) return;
		dst.Tint = src.Tint;
		dst.BodyGroups = src.BodyGroups;
		int cnt = Math.Min( src.Materials.Count, dst.Materials.Count );
		for ( int i = 0; i < cnt; i++ )
			dst.Materials.SetOverride( i, src.Materials.HasOverride( i ) ? src.Materials.GetOverride( i ) : null );
		for ( int i = cnt; i < dst.Materials.Count; i++ )
			dst.Materials.SetOverride( i, null );
		dst.Materials.Apply();
	}

	public bool TryGetBoneWorld( string valveOrHumanBone, out Transform tx, out bool isValve )
	{
		if ( Fake?.IsFaked == true )
		{
			if ( Fake.RagdollRenderer.IsValid() )
			{
				string vb = ZValveBipedRetarget.ToValveBoneName( valveOrHumanBone );
				// Prefer live Rubikon BoneObject transforms over stale pre-physics TryGetBoneTransform
				var vbo = ZBoneUtil.GetBoneObject( Fake.RagdollRenderer, vb );
				if ( vbo.IsValid() && float.IsFinite( vbo.WorldPosition.x ) && float.IsFinite( vbo.WorldRotation.w ) )
				{
					tx = vbo.WorldTransform.WithScale( 1f );
					isValve = true;
					return true;
				}
				var hbo = ZBoneUtil.GetBoneObject( Fake.RagdollRenderer, valveOrHumanBone );
				if ( hbo.IsValid() && float.IsFinite( hbo.WorldPosition.x ) && float.IsFinite( hbo.WorldRotation.w ) )
				{
					tx = hbo.WorldTransform.WithScale( 1f );
					isValve = false;
					return true;
				}
				if ( ZBoneUtil.TryGetBoneTransform( Fake.RagdollRenderer, vb, out tx ) ) { isValve = true; return true; }
				if ( ZBoneUtil.TryGetBoneTransform( Fake.RagdollRenderer, valveOrHumanBone, out tx ) ) { isValve = false; return true; }
			}
			// NEVER fall through to standing Retarget/BodyRenderer while faked (prevents floating armor/props at standing height!)
			tx = global::Transform.Zero;
			isValve = false;
			return false;
		}
		if ( HasGModBody && Retarget.IsValid() )
		{
			string vb = ZValveBipedRetarget.ToValveBoneName( valveOrHumanBone );
			if ( Retarget.TryGetValveBoneWorld( vb, out tx ) ) { isValve = true; return true; }
		}
		if ( BodyRenderer.IsValid() && ZBoneUtil.TryGetBoneTransform( BodyRenderer, valveOrHumanBone, out tx ) )
		{
			isValve = false;
			return true;
		}
		tx = global::Transform.Zero;
		isValve = false;
		return false;
	}

	private bool IsAppearanceDirty()
	{
		if ( _appliedClothingRev != ClothingRevision + (Armor?.ArmorRevision ?? 0) ) return true;
		if ( _appliedGModGen != ZGModContent.IndexGeneration ) return true;
		if ( !string.Equals( _appliedCitizenKey, CitizenModelKey, StringComparison.Ordinal ) ) return true;
		if ( !string.Equals( _appliedJacketKey, JacketKey, StringComparison.Ordinal ) ) return true;
		if ( !string.Equals( _appliedPantsKey, PantsKey, StringComparison.Ordinal ) ) return true;
		if ( !string.Equals( _appliedBootsKey, BootsKey, StringComparison.Ordinal ) ) return true;
		if ( _appliedFacemap != FacemapIndex || _appliedGloves != GloveIndex ) return true;
		if ( !string.Equals( _appliedHatAcc, HatAccessory, StringComparison.Ordinal ) ) return true;
		if ( !string.Equals( _appliedFaceAcc, FaceAccessory, StringComparison.Ordinal ) ) return true;
		if ( !string.Equals( _appliedBodyAcc, BodyAccessory, StringComparison.Ordinal ) ) return true;
		if ( !string.Equals( _appliedOutfitId, OutfitId, StringComparison.Ordinal ) ) return true;
		if ( _appliedPlayerClass != PlayerClass || _appliedSlugVar != SlugcatVariant || _appliedDisguised != DisguisedAsTraitor ) return true;
		Color curCol = PlayerData.IsValid() ? PlayerData.PlayerColor : new Color( 0.72f, 0.12f, 0.12f );
		if ( _appliedPlayerColor != curCol ) return true;
		string aHead = Armor.IsValid() ? Armor.HeadId : "";
		string aFace = Armor.IsValid() ? Armor.FaceId : "";
		string aEyes = Armor.IsValid() ? Armor.EyesId : "";
		string aEars = Armor.IsValid() ? Armor.EarsId : "";
		string aTorso = Armor.IsValid() ? Armor.TorsoId : "";
		string aBack = Armor.IsValid() ? Armor.BackpackId : "";
		if ( !string.Equals( _appliedArmorHead, aHead, StringComparison.Ordinal )
			|| !string.Equals( _appliedArmorFace, aFace, StringComparison.Ordinal )
			|| !string.Equals( _appliedArmorEyes, aEyes, StringComparison.Ordinal )
			|| !string.Equals( _appliedArmorEars, aEars, StringComparison.Ordinal )
			|| !string.Equals( _appliedArmorTorso, aTorso, StringComparison.Ordinal )
			|| !string.Equals( _appliedArmorBackpack, aBack, StringComparison.Ordinal ) )
			return true;
		return false;
	}

	private void SnapshotAppliedAppearance()
	{
		_appliedClothingRev = ClothingRevision + (Armor?.ArmorRevision ?? 0);
		_appliedGModGen = ZGModContent.IndexGeneration;
		_appliedCitizenKey = CitizenModelKey;
		_appliedJacketKey = JacketKey;
		_appliedPantsKey = PantsKey;
		_appliedBootsKey = BootsKey;
		_appliedFacemap = FacemapIndex;
		_appliedGloves = GloveIndex;
		_appliedHatAcc = HatAccessory;
		_appliedFaceAcc = FaceAccessory;
		_appliedBodyAcc = BodyAccessory;
		_appliedOutfitId = OutfitId;
		_appliedPlayerClass = PlayerClass;
		_appliedSlugVar = SlugcatVariant;
		_appliedDisguised = DisguisedAsTraitor;
		_appliedPlayerColor = PlayerData.IsValid() ? PlayerData.PlayerColor : new Color( 0.72f, 0.12f, 0.12f );
		_appliedArmorHead = Armor.IsValid() ? Armor.HeadId : "";
		_appliedArmorFace = Armor.IsValid() ? Armor.FaceId : "";
		_appliedArmorEyes = Armor.IsValid() ? Armor.EyesId : "";
		_appliedArmorEars = Armor.IsValid() ? Armor.EarsId : "";
		_appliedArmorTorso = Armor.IsValid() ? Armor.TorsoId : "";
		_appliedArmorBackpack = Armor.IsValid() ? Armor.BackpackId : "";
	}

	public void RebuildClothing()
	{
		if ( !BodyRenderer.IsValid() ) return;
		SnapshotAppliedAppearance();
		int nonceSnap = ++_appliedRebuildNonce;
		_materialsRetryPending = false;
		_materialsRetryCount = 0;

		bool loadedGMod = false;
		bool rebuiltAttachmentsSync = false;
		if ( GModBodyRenderer.IsValid() && (ZGModContent.IsGModMounted || ZGModContent.IsCssMounted || ZGModContent.IsHl2Mounted) )
		{
			var (canonical, isClass, isFem) = ResolvePlayerModelPath( PlayerClass, SlugcatVariant, CitizenModelKey, DisguisedAsTraitor );
			IsFemaleModel = isFem;
			string resolved = ResolveFallbackValveModelPath( canonical, isFem );

			if ( !string.IsNullOrEmpty( resolved ) )
			{
				loadedGMod = true;
				void ApplyBodyModel( Model m )
				{
					if ( !IsValid || !GModBodyRenderer.IsValid() || m is null || _appliedRebuildNonce != nonceSnap ) return;
					GModBodyRenderer.Model = m;
					GModBodyRenderer.UseAnimGraph = false;
					Retarget?.InvalidateCache();
					UpdateBodyRenderType();
					var (_, curIsClass, _) = ResolvePlayerModelPath( PlayerClass, SlugcatVariant, CitizenModelKey, DisguisedAsTraitor );
					Color curCol = PlayerData.IsValid() ? PlayerData.PlayerColor : new Color( 0.72f, 0.12f, 0.12f );
					bool matOk = ApplyCitizenMaterials( GModBodyRenderer, CitizenModelKey, JacketKey, PantsKey, BootsKey, FacemapIndex, GloveIndex, curIsClass, PlayerClass, SlugcatVariant, curCol );
					_hadGModSceneModel = GModBodyRenderer.SceneModel is not null;
					if ( !matOk )
					{
						_materialsRetryPending = true;
						_materialsRetryCount = 0;
						_nextMaterialsRetryAt = Time.Now + 0.15f;
					}
					RebuildArmorProps();
					RebuildBandageOverlays();
					RebuildAccessories();
					RebuildTourniquetsAndStumps();
					UpdateBodyRenderType();
					UpdateArmorProps();
					UpdateAccessories();
					UpdateTourniquetsAndStumps();
				}
				var mdl = ZGModContent.GetModelOrFallback( resolved, null, ApplyBodyModel, out bool ok );
				if ( ok && mdl is not null )
				{
					ApplyBodyModel( mdl );
					rebuiltAttachmentsSync = true;
				}
			}
		}
		if ( !loadedGMod && GModBodyRenderer.IsValid() )
		{
			GModBodyRenderer.Model = null;
			GModBodyRenderer.Enabled = false;
			IsFemaleModel = false;
			Retarget?.InvalidateCache();
		}

		if ( !loadedGMod )
		{
			var cc = new ClothingContainer();
			string effectiveOutfit = DisguisedAsTraitor ? "cls_swat" : OutfitId;
			if ( !DisguisedAsTraitor && PlayerClass == ZPlayerClassId.Default
				&& (string.IsNullOrEmpty( effectiveOutfit ) || effectiveOutfit.StartsWith( "civ_", StringComparison.Ordinal ))
				&& !string.IsNullOrEmpty( JacketKey ) && !string.Equals( JacketKey, "normal", StringComparison.OrdinalIgnoreCase ) )
			{
				effectiveOutfit = MapJacketToOutfitId( JacketKey );
			}
			var preset = ZAppearanceDatabase.GetPreset( effectiveOutfit );
			bool hasHeadArmor = Armor.IsValid() && Armor.GetEquipped().Any( x => x.Slot == ZArmorSlot.Head );
			bool hasFaceArmor = Armor.IsValid() && Armor.GetEquipped().Any( x => x.Slot == ZArmorSlot.Face );
			foreach ( var p in preset.ClothingPaths )
			{
				if ( hasHeadArmor && p.Contains( "/hat/", StringComparison.OrdinalIgnoreCase ) ) continue;
				var c = ZAppearanceDatabase.LoadClothing( p );
				if ( c is not null ) cc.Add( c );
			}
			bool hasHeadCover = preset.ClothingPaths.Any( x => x.Contains( "/hat/", StringComparison.OrdinalIgnoreCase ) ) || hasHeadArmor || hasFaceArmor;
			int seed = Math.Abs( (RpName ?? "player").GetHashCode() );
			if ( !hasHeadCover )
			{
				var hc = ZAppearanceDatabase.LoadClothing( CivilianHairs[seed % CivilianHairs.Length] );
				if ( hc is not null ) cc.Add( hc );
			}
			if ( !hasFaceArmor )
			{
				var bp = CivilianBeards[(seed / 11) % CivilianBeards.Length];
				if ( !string.IsNullOrEmpty( bp ) )
				{
					var bc = ZAppearanceDatabase.LoadClothing( bp );
					if ( bc is not null ) cc.Add( bc );
				}
			}
			if ( Armor.IsValid() )
			{
				foreach ( var (_, def, _) in Armor.GetEquipped() )
				{
					if ( def.IsInbuilt || !string.IsNullOrEmpty( ZGModContent.ResolveArmorWearModelPath( def.Id ) ) ) continue;
					var c = ZAppearanceDatabase.LoadClothing( def.ClothingPath );
					if ( c is not null )
					{
						var entry = cc.Add( c );
						if ( entry is not null ) entry.Tint = def.Tint.r;
					}
				}
			}
			var dresser = Dresser.GetOrCreate( BodyRenderer );
			dresser.UpdateAppearance( cc );
			dresser.Apply( cc );
			BodyRenderer.Tint = DisguisedAsTraitor ? new Color( 0.25f, 0.25f, 0.28f ) : preset.BodyTint;
		}
		else
		{
			foreach ( var ch in BodyRenderer.GameObject.Children )
				if ( ch.IsValid() && ch.Tags.Has( "clothing" ) ) ch.Enabled = false;
		}

		if ( !rebuiltAttachmentsSync )
		{
			RebuildArmorProps();
			RebuildAccessories();
			RebuildBandageOverlays();
			RebuildTourniquetsAndStumps();
			UpdateBodyRenderType();
			UpdateArmorProps();
			UpdateAccessories();
			UpdateTourniquetsAndStumps();
		}
	}

	internal static bool ShouldSkipAllArmorRender( ZPlayerClassId cls, bool disguised )
		=> disguised || cls is ZPlayerClassId.Slugcat or ZPlayerClassId.HeadcrabZombie or ZPlayerClassId.Furry
			or ZPlayerClassId.SWAT or ZPlayerClassId.NationalGuard or ZPlayerClassId.CommanderForces;

	internal static bool ShouldSkipArmorPiece( ZPlayerClassId cls, ZArmorSlot slot, string armorId )
		=> (slot == ZArmorSlot.Torso && cls is ZPlayerClassId.Combine or ZPlayerClassId.Metrocop or ZPlayerClassId.Gordon)
			|| (armorId == "gordon_helmet" && cls == ZPlayerClassId.Gordon);

	internal static bool IsBoneMergeArmor( string armorId, bool isFemale )
		=> armorId is "gasmask1" or "balaclava" or "gordon_helmet" || (!isFemale && armorId is "vest2" or "vest8");

	internal static string ResolveWornArmorModelPath( string armorId, bool isFemale )
	{
		if ( isFemale && armorId == "balaclava" )
		{
			var femMask = ZGModContent.ResolvePath( "mount://gmod/models/distac/feminine_mask.mdl.vmdl" );
			if ( !string.IsNullOrEmpty( femMask ) ) return femMask;
		}
		return ZGModContent.ResolveArmorWearModelPath( armorId );
	}

	internal static ZArmorFit ResolveArmorFit( string id, ZArmorSlot slot, bool isFemale )
	{
		static ZArmorFit Make( string bone, Vector3 off, Angles rot, float scale, string mat, bool noFp,
			Vector3 femDelta, float femScale, bool isFem, Vector3? femOff = null, Angles? femRot = null )
			=> new(
				bone,
				isFem && femOff.HasValue ? femOff.Value : off,
				isFem && femRot.HasValue ? femRot.Value : rot,
				isFem ? femScale : scale,
				mat, noFp, true,
				isFem ? femDelta : Vector3.Zero );

		return id switch
		{
			// ballisticvest.vmdl bind mesh spans local Z=-0.29..+17.74 (no S1 root sequence shift); Spine2 off.x=-4.2 seats straps flush on shoulders
			"vest1"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( -4.2f, 3.0f, 0f ), new Angles( 0, 90, 90 ), 1.00f, null, false,
				new Vector3( -1.6f, 0f, 1.0f ), 0.92f, isFemale ),
			"vest2"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( -1f, 2f, 0f ), new Angles( 0, 90, 90 ), 1.00f, null, false,
				Vector3.Zero, 0.95f, isFemale, femOff: new Vector3( -3f, 1f, 0f ) ),
			"vest3"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( -9f, 3.2f, 0f ), new Angles( 0, 90, 90 ), 0.88f,
				"mount://gmod/materials/models/lightvest/accs_diff_000_b_uni.vmt.vmat", false,
				new Vector3( -1.8f, 0f, 0.9f ), 0.84f, isFemale ),
			"vest4"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( -9f, 3.2f, 0f ), new Angles( 0, 90, 90 ), 0.88f,
				"mount://gmod/materials/models/lightvest/accs_diff_000_a_uni.vmt.vmat", false,
				new Vector3( -1.8f, 0f, 0.9f ), 0.84f, isFemale ),
			"vest5"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( -0.4f, 2.9f, 0f ), new Angles( 0, 92, 90 ), 0.90f, null, false,
				new Vector3( -1.5f, 0f, 0.7f ), 0.84f, isFemale ),
			"vest6"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( -9f, 2.5f, 0f ), new Angles( 0, 92, 90 ), 1.00f, null, false,
				Vector3.Zero, 0.95f, isFemale, femOff: new Vector3( -11f, 2f, 0f ), femRot: new Angles( 0, 90, 90 ) ),
			"vest7"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( 0f, 2.7f, 0f ), new Angles( 0, 90, 90 ), 0.88f, null, false,
				new Vector3( -1.0f, 0f, 1.2f ), 0.84f, isFemale, femRot: new Angles( 0, 95, 90 ) ),
			"vest8"         => Make( "ValveBiped.Bip01_Spine2", new Vector3( -1f, 2f, 0f ), new Angles( 0, 90, 90 ), 0.96f, null, false,
				Vector3.Zero, 0.95f, isFemale, femOff: new Vector3( -3f, 1f, 0f ) ),
			"ego_equalizer" => Make( "ValveBiped.Bip01_Spine2", new Vector3( -8f, 2.5f, 0f ), new Angles( 0, 92, 90 ), 0.95f,
				"mount://gmod/materials/models/lightvest/accs_diff_000_d_uni.vmt.vmat", false,
				Vector3.Zero, 0.95f, isFemale, femOff: new Vector3( -11f, 2f, 0f ), femRot: new Angles( 0, 90, 90 ) ),
			"helmet1"       => Make( "ValveBiped.Bip01_Head1", new Vector3( 1f, -2f, 0f ), new Angles( 180, 110, 90 ), 1.00f,
				"mount://gmod/materials/sal/hanker.vmt.vmat", true,
				new Vector3( -1f, 0f, 0f ), 0.92f, isFemale ),
			"helmet2"       => Make( "ValveBiped.Bip01_Head1", new Vector3( 2.6f, 0f, 0f ), new Angles( 180, 110, 90 ), 1.00f, null, true,
				new Vector3( -1f, 0f, 0f ), 1.00f, isFemale ),
			"helmet3"       => Make( "ValveBiped.Bip01_Head1", new Vector3( 2f, 0.2f, 0f ), new Angles( 180, 110, 90 ), 1.00f, null, true,
				new Vector3( -1.2f, 0f, 0.5f ), 1.00f, isFemale ),
			"helmet4"       => Make( "ValveBiped.Bip01_Head1", new Vector3( 2.2f, -1f, 0f ), new Angles( 180, 100, 90 ), 0.90f, null, true,
				new Vector3( -1f, 0f, 0.1f ), 0.90f, isFemale ),
			"helmet5"       => Make( "ValveBiped.Bip01_Head1", new Vector3( 0f, 0f, 0f ), new Angles( 180, 100, 90 ), 1.00f, null, true,
				new Vector3( -0.9f, 0f, 0.3f ), 0.94f, isFemale ),
			"helmet6"       => Make( "ValveBiped.Bip01_Head1", new Vector3( 2.5f, -0.8f, 0f ), new Angles( 180, 95, 90 ), 1.00f, null, true,
				new Vector3( -0.6f, 0f, 0.3f ), 1.00f, isFemale ),
			"helmet7"       => Make( "ValveBiped.Bip01_Head1", new Vector3( 7f, -3.8f, -3.8f ), new Angles( -45, -65, 90 ), 1.00f, null, true,
				new Vector3( -1.2f, 0f, 0.5f ), 1.00f, isFemale ),
			"gordon_helmet" => Make( "ValveBiped.Bip01_Head1", new Vector3( 2f, 0f, 0f ), new Angles( 180, 100, 90 ), 1.00f, null, true,
				Vector3.Zero, 1.00f, isFemale ),
			"headphones1"   => Make( "ValveBiped.Bip01_Head1", new Vector3( 2.2f, 0f, 0f ), new Angles( 0, 100, 90 ), 0.90f, null, true,
				new Vector3( -0.5f, 0f, 1f ), 0.85f, isFemale ),
			"mask1"         => Make( "ValveBiped.Bip01_Head1", new Vector3( 4.55f, -0.8f, 0f ), new Angles( 180, 90, 90 ), 1.00f,
				"mount://gmod/materials/griggs/models/ballistic_mask_grunt.vmt.vmat", true,
				new Vector3( -1.2f, 0f, 0.15f ), 0.97f, isFemale ),
			"gasmask1"      => Make( "ValveBiped.Bip01_Head1", new Vector3( 3f, -2f, -0.5f ), new Angles( -90, 90, 0 ), 1.00f, null, true,
				new Vector3( -1f, 0f, 0f ), 0.98f, isFemale ),
			"mask2"         => Make( "ValveBiped.Bip01_Head1", new Vector3( 0f, 0.3f, 0f ), new Angles( -90, 180, 90 ), 1.03f, null, true,
				new Vector3( -1f, 0f, 0.5f ), 1.00f, isFemale ),
			"nvg1"          => Make( "ValveBiped.Bip01_Head1", new Vector3( 1.6f, 0.6f, 0f ), new Angles( 0, -90, -90 ), 0.95f, null, true,
				new Vector3( -1f, 0f, 0.5f ), 0.92f, isFemale ),
			"balaclava"     => Make( "ValveBiped.Bip01_Head1", new Vector3( 0.6f, -0.95f, 0f ), new Angles( 180, 100, 90 ), 0.95f, null, true,
				new Vector3( -0.6f, -0.6f, 0f ), 0.95f, isFemale ),
			"backpack1"     => Make( "ValveBiped.Bip01_Spine4", new Vector3( -3f, 0f, 0f ), new Angles( 0, 90, 90 ), 0.75f, null, false,
				Vector3.Zero, 0.60f, isFemale, femOff: new Vector3( -3f, -1f, 0f ) ),
			_ => slot is ZArmorSlot.Torso or ZArmorSlot.Backpack
				? Make( "ValveBiped.Bip01_Spine2", Vector3.Zero, new Angles( 0, 90, 90 ), 0.92f, null, false, Vector3.Zero, 0.88f, isFemale )
				: Make( "ValveBiped.Bip01_Head1", new Vector3( 2f, 0f, 0f ), new Angles( 180, 100, 90 ), 0.92f, null, true, Vector3.Zero, 0.90f, isFemale )
		};
	}

	internal static void ApplyArmorPropTransform( GameObject go, Transform boneWorld, in ZArmorFit fit, float nvgFlipDeg = 0f )
	{
		var b = boneWorld.WithScale( 1f );
		var br = b.Rotation;
		var basePos = b.Position;
		if ( fit.FemDelta != Vector3.Zero )
		{
			// Exact sh_equiprender.lua:199: Forward*x + Up*y + Right*z
			basePos += br.Forward * fit.FemDelta.x + br.Up * fit.FemDelta.y + br.Right * fit.FemDelta.z;
		}
		var finalRot = br * fit.Rot.ToRotation();
		if ( MathF.Abs( nvgFlipDeg ) > 0.05f )
			finalRot = Rotation.FromAxis( finalRot.Right, nvgFlipDeg ) * finalRot;
		go.WorldPosition = basePos + br * fit.Offset;
		go.WorldRotation = finalRot;
		go.WorldScale = fit.Scale;
	}

	private static readonly string[] CivilianHairs =
	[
		"models/citizen_clothes/hair/hair_shortscruffy/hair_shortscruffy_brown.clothing",
		"models/citizen_clothes/hair/hair_slickedback/hair_slickedback.clothing",
		"models/citizen_clothes/hair/hair_thinning_short/thinning_short.clothing",
		"models/citizen_clothes/hair/hair_balding/hair_baldingbrown.clothing",
		"models/citizen_clothes/hair/hair_bobcut/hair_bobcut.clothing",
		"models/citizen_clothes/hair/hair_longbrown/Models/hair_longbrown.clothing",
		"models/citizen_clothes/hair/hair_messy_bun/hair_messy_bun.clothing",
		"models/citizen_clothes/hair/hair_tight_ponytail/hair_tight_ponytail_brown.clothing",
		"models/citizen_clothes/hair/hair_short_braids/hair_short_braids.clothing",
		"models/citizen_clothes/hair/hair_slicked_back_balding/hair_slicked_back_balding.clothing"
	];

	private static readonly string[] CivilianBeards =
	[
		null, null, null,
		"models/citizen_clothes/hair/goatee/goatee.clothing",
		"models/citizen_clothes/hair/medium_beard/medium_beard.clothing",
		"models/citizen_clothes/hair/moustache/moustache.clothing",
		"models/citizen_clothes/hair/patchy_beard/patchy_beard.clothing"
	];

	private static readonly int[] Helmet2Skins = [ 0, 1, 3, 7, 10, 11, 14 ];

	private static void ApplyModelSkin( ModelRenderer mr, int skin )
	{
		if ( !mr.IsValid() || mr.Model is null || skin < 0 ) return;
		if ( skin < mr.Model.MaterialGroupCount )
		{
			string grp = mr.Model.GetMaterialGroupName( skin );
			if ( !string.IsNullOrEmpty( grp ) )
				mr.MaterialGroup = grp;
		}
	}

	private static void ApplySubMat0( ModelRenderer mr, Material matOv )
	{
		if ( !mr.IsValid() || matOv is null ) return;
		mr.Materials.SetOverride( 0, matOv );
		mr.Materials.Apply();
	}

	private void RebuildArmorProps()
	{
		foreach ( var ap in _armorProps )
			if ( ap.Go.IsValid() ) ap.Go.Destroy();
		_armorProps.Clear();
		foreach ( var old in GameObject.Children.Where( c => c.IsValid() && c.Name.StartsWith( "Armor_", StringComparison.Ordinal ) ).ToArray() )
			old.Destroy();
		if ( GModBodyRenderer.IsValid() )
		{
			foreach ( var old in GModBodyRenderer.GameObject.Children.Where( c => c.IsValid() && c.Name.StartsWith( "ArmorBM_", StringComparison.Ordinal ) ).ToArray() )
				old.Destroy();
		}
		DisableRagdollClothingClones( "ArmorBM_" );
		if ( !Armor.IsValid() || !BodyRenderer.IsValid() ) return;
		// Exact sh_equiprender.lua:34-43,130 blmodels skip (built-in tactical armor / non-human skeletons)
		if ( HasGModBody && ShouldSkipAllArmorRender( PlayerClass, DisguisedAsTraitor ) )
			return;

		int nonceSnap = _appliedRebuildNonce;
		int skinSeed = Math.Abs( (RpName ?? "p").GetHashCode() );
		foreach ( var (slot, def, _) in Armor.GetEquipped() )
		{
			if ( def.IsInbuilt ) continue;
			// Exact sh_equiprender.lua:45-89,135 blVestmodels skip (Combine, Metrocop, Gordon HEV already have built-in torso armor)
			if ( HasGModBody && ShouldSkipArmorPiece( PlayerClass, slot, def.Id ) )
				continue;

			var mp = ResolveWornArmorModelPath( def.Id, IsFemaleModel );
			if ( string.IsNullOrEmpty( mp ) ) continue;
			var fit = ResolveArmorFit( def.Id, slot, IsFemaleModel );
			string matPath = fit.MatOverride;
			if ( string.IsNullOrEmpty( matPath ) && ZGModAssets.Armor.TryGetValue( def.Id, out var aAsset ) )
				matPath = aAsset.MaterialOverride;
			Material matOv = string.IsNullOrEmpty( matPath ) ? null : ZGModContent.ResolveMaterial( matPath );
			int armorSkin = def.Id == "helmet2" ? Helmet2Skins[skinSeed % Helmet2Skins.Length] : -1;

			// Exact binary-verified EF_BONEMERGE: gasmask1, balaclava, gordon_helmet (7-bone ValveBiped), and male-only vest2/vest8
			// (vest6/ego_equalizer sswat_armor.mdl has 0 ValveBiped bones -> Spine2 prop; female vest2/vest8 use non-BoneMerge offsets matching ZCorpse)
			bool isBoneMerge = HasGModBody && GModBodyRenderer.IsValid() && IsBoneMergeArmor( def.Id, IsFemaleModel );
			if ( isBoneMerge )
			{
				var go = new GameObject( true, $"ArmorBM_{def.Id}" ) { Parent = GModBodyRenderer.GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "clothing" );
				var smr = go.AddComponent<SkinnedModelRenderer>();
				smr.BoneMergeTarget = GModBodyRenderer;
				smr.UseAnimGraph = false;
				void ApplyBmMat( Model loaded, bool fromAsync )
				{
					smr.Model = loaded;
					if ( armorSkin >= 0 ) ApplyModelSkin( smr, armorSkin );
					ZGModContent.FixMissingMaterials( smr, false );
					ApplySubMat0( smr, matOv );
					if ( fromAsync ) UpdateArmorProps();
				}
				var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
				{
					if ( go.IsValid() && smr.IsValid() && _appliedRebuildNonce == nonceSnap ) ApplyBmMat( loaded, true );
				}, out bool ok );
				if ( ok && mdl is not null ) ApplyBmMat( mdl, false );
				_armorProps.Add( (go, smr, null, true, fit) );
				continue;
			}
			var ago = new GameObject( true, $"Armor_{def.Id}" );
			ago.Parent = GameObject;
			ago.NetworkMode = NetworkMode.Never;
			ago.Tags.Add( "clothing" );
			ago.WorldScale = fit.Scale;
			var mr = ago.AddComponent<ModelRenderer>();
			void ApplyPropMat( Model loaded, bool fromAsync )
			{
				mr.Model = loaded;
				if ( armorSkin >= 0 ) ApplyModelSkin( mr, armorSkin );
				ZGModContent.FixMissingMaterials( mr, false );
				ApplySubMat0( mr, matOv );
				if ( fromAsync ) UpdateArmorProps();
			}
			var amdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
			{
				if ( ago.IsValid() && mr.IsValid() && _appliedRebuildNonce == nonceSnap ) ApplyPropMat( loaded, true );
			}, out bool aok );
			if ( aok && amdl is not null ) ApplyPropMat( amdl, false );
			_armorProps.Add( (ago, null, mr, false, fit) );
		}
	}

	private void DisableRagdollClothingClones( string namePrefix )
	{
		void Sweep( GameObject ragGo )
		{
			if ( !ragGo.IsValid() ) return;
			foreach ( var ch in ragGo.Children )
			{
				if ( ch.IsValid() && ch.Enabled && ch.Name.StartsWith( namePrefix, StringComparison.Ordinal ) )
					ch.Enabled = false;
			}
		}
		if ( Fake.IsValid() )
		{
			Sweep( Fake.RagdollObject );
			if ( Fake.OldRagdollRenderer.IsValid() )
				Sweep( Fake.OldRagdollRenderer.GameObject );
		}
	}

	private static bool HasValveBipedBones( Model mdl )
	{
		if ( mdl is null || mdl.BoneCount <= 0 ) return false;
		if ( _valveBonesModelCache.TryGetValue( mdl, out bool cached ) ) return cached;
		bool found = false;
		foreach ( var b in mdl.Bones.AllBones )
		{
			if ( ZBoneUtil.HasValveBipedPrefix( b.Name ) )
			{
				found = true;
				break;
			}
		}
		_valveBonesModelCache[mdl] = found;
		return found;
	}

	private void SyncBoneMergeToRagdoll( SkinnedModelRenderer smr, bool shrinkHead )
	{
		var rag = Fake?.RagdollRenderer;
		if ( !smr.IsValid() || smr.Model is null || smr.SceneModel is null || !rag.IsValid() ) return;
		if ( smr.BoneMergeTarget != rag )
			smr.BoneMergeTarget = rag;
		int bmBones = smr.SceneModel.Model?.BoneCount ?? 0;
		if ( bmBones <= 0 ) return;
		smr.WorldTransform = rag.WorldTransform;
		var bmRoot = rag.WorldTransform;
		if ( _bmWorldBuf is null || _bmWorldBuf.Length < bmBones )
		{
			_bmWorldBuf = new Transform[bmBones];
			_bmHasBuf = new bool[bmBones];
		}
		Array.Clear( _bmHasBuf, 0, bmBones );
		// Preserve scale=1 on ShadowsOnly headgear so 1P player shadows still show worn helmets/masks/hats
		bool actuallyShrinkHead = shrinkHead && smr.RenderType == ModelRenderer.ShadowRenderType.On;
		foreach ( var bb in smr.Model.Bones.AllBones )
		{
			if ( bb.Index < 0 || bb.Index >= bmBones || string.IsNullOrEmpty( bb.Name ) ) continue;
			Transform wt;
			var bo = ZBoneUtil.GetBoneObject( rag, bb.Name );
			if ( !bo.IsValid() && bb.Name.StartsWith( "ValveBiped_", StringComparison.OrdinalIgnoreCase ) )
				bo = rag.GetBoneObject( string.Concat( "ValveBiped.", bb.Name.AsSpan( 11 ) ) );
			if ( bo.IsValid() && float.IsFinite( bo.WorldPosition.x ) && float.IsFinite( bo.WorldRotation.w ) )
				wt = bo.WorldTransform.WithScale( 1f );
			else if ( ZBoneUtil.TryGetBoneTransform( rag, bb.Name, out wt )
				|| (bb.Name.StartsWith( "ValveBiped_", StringComparison.OrdinalIgnoreCase ) && rag.TryGetBoneTransform( string.Concat( "ValveBiped.", bb.Name.AsSpan( 11 ) ), out wt )) )
				wt = wt.WithScale( 1f );
			else if ( bb.Parent is { Index: >= 0 } p && p.Index < bmBones && _bmHasBuf[p.Index] )
			{
				// Propagate unmatched child/jigglebone transforms (ribbons, headbands, armbands, hood tails) from resolved parent
				var rel = p.LocalTransform.WithScale( 1f ).ToLocal( bb.LocalTransform.WithScale( 1f ) );
				wt = _bmWorldBuf[p.Index].WithScale( 1f ).ToWorld( rel );
				if ( _bmWorldBuf[p.Index].Scale.x < 0.05f )
					wt = wt.WithScale( 0.001f );
			}
			else
				continue;

			if ( actuallyShrinkHead && ZBoneUtil.NameEquals( bb.Name, "ValveBiped.Bip01_Head1" ) )
				wt = wt.WithScale( 0.001f );
			_bmWorldBuf[bb.Index] = wt;
			_bmHasBuf[bb.Index] = true;
			var loc = bmRoot.ToLocal( wt );
			loc.Scale = wt.Scale;
			smr.SceneModel.SetBoneOverride( bb.Index, in loc );
		}
	}

	public void UpdateArmorProps()
	{
		bool faked = Fake?.IsFaked == true;
		if ( faked ) DisableRagdollClothingClones( "ArmorBM_" );
		if ( _armorProps.Count == 0 ) return;
		bool hide = !(Organism?.Alive ?? true);
		bool goPro = ZConVars.GoProMode && ZConVars.AllowGoPro;
		bool tpActive = ZConVars.ThirdPerson && _thirdPersonAimLerp > 0.9f;
		bool tpFake = ZConVars.ThirdPerson && !ZConVars.FirstPersonRagdoll && _thirdPersonAimLerp > 0.9f;
		bool isSpecFp = ZSpectator.LocalFirstPersonTarget == this;
		bool isTrueFp = (isSpecFp || (IsLocalHuman && !tpActive && !goPro)) && !faked;
		bool isFakeFp = (isSpecFp || (IsLocalHuman && !tpFake && !goPro && !(ZConVars.RagdollCombat && !ZConVars.FirstPersonRagdoll))) && faked;
		bool hideFpHead = isTrueFp || isFakeFp;
		if ( _nvgFlipLastTime != Time.Now )
		{
			_nvgFlipLastTime = Time.Now;
			_nvgFlipRot = ZMath.LerpFT( 0.2f, _nvgFlipRot, Armor?.NvgActive != true ? 25f : 0f );
		}
		foreach ( var (go, smr, mr, isBoneMerge, fit) in _armorProps )
		{
			if ( !go.IsValid() ) continue;
			if ( isBoneMerge )
			{
				bool bmOk = !hide && smr.IsValid() && smr.Model is not null && (!faked || Fake?.RagdollRenderer.IsValid() == true);
				go.Enabled = bmOk;
				if ( smr.IsValid() )
				{
					smr.RenderType = (hideFpHead && fit.NoRenderFp) ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
					if ( bmOk && faked )
					{
						SyncBoneMergeToRagdoll( smr, hideFpHead && fit.NoRenderFp );
					}
					else if ( bmOk && smr.BoneMergeTarget != GModBodyRenderer )
					{
						// Restore standing GModBody target & clear ragdoll SetBoneOverride ONCE upon unfaking (never wipe Retarget's standing overrides!)
						smr.BoneMergeTarget = GModBodyRenderer;
						smr.LocalTransform = new Transform( Vector3.Zero, Rotation.Identity, 1f );
						if ( smr.SceneModel is not null && smr.SceneModel.HasBoneOverrides() )
							smr.SceneModel.ClearBoneOverrides();
					}
				}
				continue;
			}
			bool show = !hide && mr.IsValid() && mr.Model is not null && (!faked || Fake?.RagdollRenderer.IsValid() == true);
			if ( mr.IsValid() )
			{
				mr.RenderType = (hideFpHead && fit.NoRenderFp) || (!HasGModBody && isTrueFp)
					? ModelRenderer.ShadowRenderType.ShadowsOnly
					: ModelRenderer.ShadowRenderType.Off;
			}
			if ( !show || !TryGetBoneWorld( fit.Bone, out var bt, out bool isValve ) )
			{
				go.Enabled = false;
				continue;
			}
			go.Enabled = true;

			if ( isValve && fit.UseValveLocal )
			{
				// Exact ent_new_nvg_base.lua:85-86: flip goggles +25 deg around local Right when NVG is off
				float nvgFlip = go.Name == "Armor_nvg1" ? _nvgFlipRot : 0f;
				ApplyArmorPropTransform( go, bt, in fit, nvgFlip );
			}
			else
			{
				var uprightRot = Rotation.LookAt( bt.Rotation.Up, bt.Rotation.Forward );
				var finalRot = uprightRot * new Angles( 0, 90, 0 ).ToRotation();
				var centerOff = mr.Model.Bounds.Center * fit.Scale;
				go.WorldRotation = finalRot;
				go.WorldPosition = bt.Position + uprightRot * (fit.Bone.Contains( "Head" ) ? new Vector3( 0, 0, 6f ) : new Vector3( 0, 0, -2f )) - finalRot * centerOff;
				go.WorldScale = fit.Scale;
			}
		}
	}

	private void RebuildAccessories()
	{
		foreach ( var a in _accProps ) if ( a.Go.IsValid() ) a.Go.Destroy();
		_accProps.Clear();
		foreach ( var old in GameObject.Children.Where( c => c.IsValid() && c.Name.StartsWith( "Acc_", StringComparison.Ordinal ) ).ToArray() )
			old.Destroy();
		if ( GModBodyRenderer.IsValid() )
		{
			foreach ( var old in GModBodyRenderer.GameObject.Children.Where( c => c.IsValid() && c.Name.StartsWith( "AccBM_", StringComparison.Ordinal ) ).ToArray() )
				old.Destroy();
		}
		DisableRagdollClothingClones( "AccBM_" );
		if ( !HasGModBody || PlayerClass is not (ZPlayerClassId.Default or ZPlayerClassId.Doctor or ZPlayerClassId.Rebel or ZPlayerClassId.Refuge or ZPlayerClassId.Police) )
			return;

		int nonceSnap = _appliedRebuildNonce;
		bool hasHeadArmor = Armor.IsValid() && Armor.HasHelmet;
		bool hasEarsArmor = Armor.IsValid() && Armor.Ears is not null;
		bool hasFaceOrEyesArmor = Armor.IsValid() && (Armor.Face is not null || Armor.Eyes is not null);
		bool hasTorsoArmor = Armor.IsValid() && Armor.Torso is not null;
		bool hasBackpackArmor = Armor.IsValid() && Armor.Backpack is not null;
		Color playerCol = PlayerData.IsValid() ? PlayerData.PlayerColor : new Color( 0.72f, 0.12f, 0.12f );
		string[] ids = [ HatAccessory, FaceAccessory, BodyAccessory ];
		foreach ( var aid in ids )
		{
			if ( string.IsNullOrEmpty( aid ) || aid == "none" ) continue;
			var def = ZGModCatalog.GetAccessory( aid );
			if ( def is null ) continue;
			// Exact new_appearance/cl_init.lua:198-206 armor-vs-accessory slot hiding
			string plc = def.Placement?.ToLowerInvariant() ?? "";
			if ( plc == "head" && hasHeadArmor ) continue;
			if ( plc == "ears" && hasEarsArmor ) continue;
			if ( plc == "face" && hasFaceOrEyesArmor ) continue;
			if ( plc == "torso" && hasTorsoArmor ) continue;
			if ( plc == "spine" && hasBackpackArmor ) continue;

			string mp = ZGModContent.ResolvePath( IsFemaleModel && !string.IsNullOrEmpty( def.FemaleModel ) ? def.FemaleModel : def.Model );
			if ( string.IsNullOrEmpty( mp ) ) continue;

			int accSkin = def.Id == "hood"
				? (string.Equals( JacketKey, "cold", StringComparison.OrdinalIgnoreCase ) ? 0 : 1)
				: def.Skin;
			Color accTint = def.Id == "bandana"
				? new Color( 0.2f, 0.2f, 0.2f )
				: (def.Colorable ? playerCol : Color.White);
			Material accSubMat0 = def.Id == "cap cool"
				? ZGModContent.ResolveMaterial( "mount://gmod/materials/distac/41/cap_fire.vmt.vmat" )
				: null;

			if ( def.BoneMerge && GModBodyRenderer.IsValid() )
			{
				var go = new GameObject( true, $"AccBM_{def.Id}" ) { Parent = GModBodyRenderer.GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "clothing" );
				var smr = go.AddComponent<SkinnedModelRenderer>();
				smr.BoneMergeTarget = GModBodyRenderer;
				smr.UseAnimGraph = false;
				smr.Tint = accTint;
				void ApplyAccBm( Model loaded, bool fromAsync )
				{
					smr.Model = loaded;
					if ( accSkin > 0 || def.Id == "hood" ) ApplyModelSkin( smr, accSkin );
					ZGModContent.ApplyBodyGroups( smr, def.BodyGroups );
					ZGModContent.FixMissingMaterials( smr, false );
					smr.Tint = accTint;
					ApplySubMat0( smr, accSubMat0 );
					if ( fromAsync ) UpdateAccessories();
				}
				var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
				{
					if ( smr.IsValid() && _appliedRebuildNonce == nonceSnap ) ApplyAccBm( loaded, true );
				}, out bool ok );
				if ( ok && mdl is not null ) ApplyAccBm( mdl, false );
				_accProps.Add( (go, smr, null, def) );
			}
			else
			{
				var go = new GameObject( true, $"Acc_{def.Id}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "clothing" );
				var mr = go.AddComponent<ModelRenderer>();
				mr.RenderType = ModelRenderer.ShadowRenderType.Off;
				mr.Tint = accTint;
				void ApplyAccProp( Model loaded, bool fromAsync )
				{
					mr.Model = loaded;
					if ( accSkin > 0 || def.Id == "hood" ) ApplyModelSkin( mr, accSkin );
					ZGModContent.ApplyBodyGroups( mr, def.BodyGroups );
					ZGModContent.FixMissingMaterials( mr, false );
					mr.Tint = accTint;
					ApplySubMat0( mr, accSubMat0 );
					if ( fromAsync ) UpdateAccessories();
				}
				var mdl = ZGModContent.GetModelOrFallback( mp, null, loaded =>
				{
					if ( mr.IsValid() && _appliedRebuildNonce == nonceSnap ) ApplyAccProp( loaded, true );
				}, out bool ok );
				if ( ok && mdl is not null ) ApplyAccProp( mdl, false );
				_accProps.Add( (go, null, mr, def) );
			}
		}
	}

	public void UpdateAccessories()
	{
		// Sync BandageOverlay & TeamBandOverlay here too so they run at Stage.UpdateBones(-10) when faked and never float in mid-air
		UpdateBandageAndTeamOverlays();
		bool faked = Fake?.IsFaked == true;
		if ( faked ) DisableRagdollClothingClones( "AccBM_" );
		if ( _accProps.Count == 0 ) return;
		bool hide = !(Organism?.Alive ?? true);
		bool goPro = ZConVars.GoProMode && ZConVars.AllowGoPro;
		bool tpActive = ZConVars.ThirdPerson && _thirdPersonAimLerp > 0.9f;
		bool tpFake = ZConVars.ThirdPerson && !ZConVars.FirstPersonRagdoll && _thirdPersonAimLerp > 0.9f;
		bool isSpecFp = ZSpectator.LocalFirstPersonTarget == this;
		bool hideFpHead = isSpecFp || (IsLocalHuman && !goPro && (!faked ? !tpActive : (!tpFake && !(ZConVars.RagdollCombat && !ZConVars.FirstPersonRagdoll))));
		foreach ( var (go, smr, mr, def) in _accProps )
		{
			if ( !go.IsValid() ) continue;
			if ( def.BoneMerge )
			{
				bool bmOk = !hide && smr.IsValid() && smr.Model is not null && (!faked || Fake?.RagdollRenderer.IsValid() == true);
				if ( bmOk && !HasValveBipedBones( smr.Model ) )
				{
					// Defensive fallback: non-ValveBiped models marked BoneMerge position via MalePos/FemalePos instead of dropping to (0,0,0)
					if ( smr.BoneMergeTarget is not null )
					{
						smr.BoneMergeTarget = null;
						if ( smr.SceneModel is not null && smr.SceneModel.HasBoneOverrides() )
							smr.SceneModel.ClearBoneOverrides();
					}
					if ( !TryGetBoneWorld( def.Bone, out var fbBt, out bool fbValve ) || !fbValve )
					{
						go.Enabled = false;
						continue;
					}
					go.Enabled = true;
					smr.RenderType = (hideFpHead && def.NoRenderFp) ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.Off;
					var fbUnscaled = fbBt.WithScale( 1f );
					go.WorldPosition = fbUnscaled.PointToWorld( IsFemaleModel ? def.FemalePos : def.MalePos );
					go.WorldRotation = fbUnscaled.Rotation * (IsFemaleModel ? def.FemaleAng : def.MaleAng).ToRotation();
					go.WorldScale = IsFemaleModel ? def.FemaleScale : def.MaleScale;
					continue;
				}
				go.Enabled = bmOk;
				if ( smr.IsValid() )
				{
					smr.RenderType = (hideFpHead && def.NoRenderFp) ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;
					if ( bmOk && faked )
					{
						SyncBoneMergeToRagdoll( smr, hideFpHead && def.NoRenderFp );
					}
					else if ( bmOk && smr.BoneMergeTarget != GModBodyRenderer )
					{
						smr.BoneMergeTarget = GModBodyRenderer;
						smr.LocalTransform = new Transform( Vector3.Zero, Rotation.Identity, 1f );
						if ( smr.SceneModel is not null && smr.SceneModel.HasBoneOverrides() )
							smr.SceneModel.ClearBoneOverrides();
					}
				}
				continue;
			}
			bool show = !hide && mr.IsValid() && mr.Model is not null && (!faked || Fake?.RagdollRenderer.IsValid() == true);
			if ( !show || !TryGetBoneWorld( def.Bone, out var bt, out bool isValve ) || !isValve )
			{
				go.Enabled = false;
				continue;
			}
			go.Enabled = true;
			mr.RenderType = (hideFpHead && def.NoRenderFp) ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.Off;
			var bUnscaled = bt.WithScale( 1f );
			go.WorldPosition = bUnscaled.PointToWorld( IsFemaleModel ? def.FemalePos : def.MalePos );
			go.WorldRotation = bUnscaled.Rotation * (IsFemaleModel ? def.FemaleAng : def.MaleAng).ToRotation();
			go.WorldScale = IsFemaleModel ? def.FemaleScale : def.MaleScale;
		}
	}

	private static readonly string[] BandageBgNames =
	[
		"Chest", "belly", "groin",
		"HandUpLeft", "HandDownLeft", "HandLeft",
		"HandUpRight", "HandDownRight", "HandRight",
		"LegUpLeft", "LegDownLeft",
		"LegUpRught", "LegDownRught"
	];

	public void RebuildBandageOverlays()
	{
		if ( !GModBodyRenderer.IsValid() ) return;
		foreach ( var old in GModBodyRenderer.GameObject.Children.Where( c => c.IsValid() && (c.Name == "BandageOverlay" || c.Name == "TeamBandOverlay") ).ToArray() )
			old.Destroy();
		DisableRagdollClothingClones( "BandageOverlay" );
		DisableRagdollClothingClones( "TeamBandOverlay" );
		BandageRenderer = null;
		TeamBandRenderer = null;
		if ( !HasGModBody || PlayerClass == ZPlayerClassId.Slugcat ) return;

		string bPath = ZGModContent.ResolvePath( IsFemaleModel ? ZGModAssets.MdlBandageFemale : ZGModAssets.MdlBandageMale );
		if ( !string.IsNullOrEmpty( bPath ) )
		{
			var bGo = new GameObject( true, "BandageOverlay" ) { Parent = GModBodyRenderer.GameObject, NetworkMode = NetworkMode.Never };
			bGo.Tags.Add( "clothing" );
			var bSmr = bGo.AddComponent<SkinnedModelRenderer>();
			bSmr.BoneMergeTarget = GModBodyRenderer;
			bSmr.UseAnimGraph = false;
			bSmr.RenderType = ModelRenderer.ShadowRenderType.Off;
			BandageRenderer = bSmr;
			void ApplyBandageModel( Model loaded )
			{
				bSmr.Model = loaded;
				ZGModContent.FixMissingMaterials( bSmr, false );
				_appliedBandageMask = -1;
				ApplyBandageMask();
			}
			var mdl = ZGModContent.GetModelOrFallback( bPath, null, loaded =>
			{
				if ( bSmr.IsValid() ) ApplyBandageModel( loaded );
			}, out bool ok );
			if ( ok && mdl is not null ) ApplyBandageModel( mdl );
		}

		bool teamMode = ZGameManager.Current?.ModeId is ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.GangWars or ZGameModeId.Riot or ZGameModeId.CrisisResponse or ZGameModeId.HL2DM;
		if ( teamMode )
		{
			string tPath = ZGModContent.ResolvePath( IsFemaleModel ? ZGModAssets.MdlTeamBandFemale : ZGModAssets.MdlTeamBandMale );
			if ( !string.IsNullOrEmpty( tPath ) )
			{
				var tGo = new GameObject( true, "TeamBandOverlay" ) { Parent = GModBodyRenderer.GameObject, NetworkMode = NetworkMode.Never };
				tGo.Tags.Add( "clothing" );
				var tSmr = tGo.AddComponent<SkinnedModelRenderer>();
				tSmr.BoneMergeTarget = GModBodyRenderer;
				tSmr.UseAnimGraph = false;
				tSmr.RenderType = ModelRenderer.ShadowRenderType.Off;
				var tCol = ZMath.TeamColor( Team );
				tSmr.Tint = tCol;
				TeamBandRenderer = tSmr;
				void ApplyTeamModel( Model loaded )
				{
					tSmr.Model = loaded;
					ZGModContent.FixMissingMaterials( tSmr, false );
					tSmr.Tint = tCol;
					UpdateBandageAndTeamOverlays();
				}
				var mdl = ZGModContent.GetModelOrFallback( tPath, null, loaded => { if ( tSmr.IsValid() ) ApplyTeamModel( loaded ); }, out bool ok );
				if ( ok && mdl is not null ) ApplyTeamModel( mdl );
			}
		}
	}

	private void ApplyBandageMask()
	{
		if ( !BandageRenderer.IsValid() || BandageRenderer.Model is null ) return;
		_appliedBandageMask = BandagedMask;
		string suffix = IsFemaleModel ? "-f" : "";
		bool isClassModel = ResolvePlayerModelPath( PlayerClass, SlugcatVariant, CitizenModelKey, DisguisedAsTraitor ).IsClassModel;
		bool ampL = Organism?.LArmAmputated ?? false;
		bool ampR = Organism?.RArmAmputated ?? false;
		bool ampLL = Organism?.LLegAmputated ?? false;
		bool ampRL = Organism?.RLegAmputated ?? false;
		for ( int i = 0; i < BandageBgNames.Length; i++ )
		{
			bool on = (BandagedMask & (1 << i)) != 0;
			// Exact weapon_bandage_sh.lua:1098-1115: never stick bandages out on amputated lower limbs or non-citizen hands
			if ( on )
			{
				if ( ampL && i is 4 or 5 ) on = false;
				else if ( ampR && i is 7 or 8 ) on = false;
				else if ( ampLL && i == 10 ) on = false;
				else if ( ampRL && i == 12 ) on = false;
				else if ( isClassModel && i is 5 or 8 ) on = false;
			}
			BandageRenderer.SetBodyGroup( BandageBgNames[i] + suffix, on ? 1 : 0 );
		}
		UpdateBandageAndTeamOverlays();
	}

	private void UpdateBandageAndTeamOverlays()
	{
		bool faked = Fake.IsValid() && Fake.IsFaked;
		bool alive = Organism?.Alive ?? true;
		bool hide = !alive;
		bool ragValid = faked && Fake.RagdollRenderer.IsValid();
		if ( faked )
		{
			// Prevent duplicate/stale cloned overlays on RagdollObject — ZPlayer's overlay is the single live source of truth
			DisableRagdollClothingClones( "BandageOverlay" );
			DisableRagdollClothingClones( "TeamBandOverlay" );
		}

		void SyncOverlay( SkinnedModelRenderer ov, bool wantVisible )
		{
			if ( !ov.IsValid() ) return;
			bool show = wantVisible && !hide && ov.Model is not null && (!faked || ragValid);
			ov.GameObject.Enabled = show;
			if ( !show ) return;
			if ( faked )
			{
				SyncBoneMergeToRagdoll( ov, shrinkHead: false );
			}
			else if ( ov.BoneMergeTarget != GModBodyRenderer )
			{
				ov.BoneMergeTarget = GModBodyRenderer;
				ov.LocalTransform = new Transform( Vector3.Zero, Rotation.Identity, 1f );
				if ( ov.SceneModel is not null && ov.SceneModel.HasBoneOverrides() )
					ov.SceneModel.ClearBoneOverrides();
			}
		}

		SyncOverlay( BandageRenderer, BandagedMask != 0 );
		SyncOverlay( TeamBandRenderer, true );
	}

	public void RebuildTourniquetsAndStumps()
	{
		foreach ( var x in _tourniquetProps ) if ( x.Go.IsValid() ) x.Go.Destroy();
		_tourniquetProps.Clear();
		foreach ( var x in _stumpProps ) if ( x.Go.IsValid() ) x.Go.Destroy();
		_stumpProps.Clear();
		foreach ( var old in GameObject.Children.Where( c => c.IsValid() && (c.Name.StartsWith( "Tourniquet_", StringComparison.Ordinal ) || c.Name.StartsWith( "Stump_", StringComparison.Ordinal )) ).ToArray() )
			old.Destroy();
		_appliedTourniquetMask = TourniquetMask;
		if ( !HasGModBody ) return;

		(string bone, Vector3 pos, Angles ang, float sc)[] tSlots =
		[
			("ValveBiped.Bip01_Neck1",      new Vector3( 0, -1.5f, -2f ), new Angles( 90, 90, 90 ), 0.8f),
			("ValveBiped.Bip01_L_UpperArm", new Vector3( 5, -0.5f, -3.2f ), new Angles( 90, 90, 90 ), 0.9f),
			("ValveBiped.Bip01_R_UpperArm", new Vector3( 7, -0.1f, -1.5f ), new Angles( 90, 90, 90 ), 0.9f),
			("ValveBiped.Bip01_L_Thigh",    new Vector3( 13, 0, -4.2f ), new Angles( 90, -90, 90 ), 1.4f),
			("ValveBiped.Bip01_R_Thigh",    new Vector3( 13, -0.3f, -2.6f ), new Angles( 90, -90, 90 ), 1.2f),
		];
		string tMdl = ZGModContent.ResolvePath( ZGModAssets.MdlTourniquetPut );
		if ( !string.IsNullOrEmpty( tMdl ) && TourniquetMask != 0 )
		{
			for ( int i = 0; i < tSlots.Length; i++ )
			{
				if ( (TourniquetMask & (1 << i)) == 0 ) continue;
				var s = tSlots[i];
				var go = new GameObject( true, $"Tourniquet_{i}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "clothing" );
				var mr = go.AddComponent<ModelRenderer>();
				mr.RenderType = ModelRenderer.ShadowRenderType.Off;
				void ApplyTq( Model l, bool fromAsync )
				{
					mr.Model = l;
					ZGModContent.FixMissingMaterials( mr, false );
					if ( fromAsync ) UpdateTourniquetsAndStumps();
				}
				var mdl = ZGModContent.GetModelOrFallback( tMdl, null, l => { if ( mr.IsValid() ) ApplyTq( l, true ); }, out bool ok );
				if ( ok && mdl is not null ) ApplyTq( mdl, false );
				_tourniquetProps.Add( (go, mr, s.bone, s.pos, s.ang, s.sc) );
			}
		}

		string sMdl = ZGModContent.ResolvePath( ZGModAssets.MdlLimbStump );
		var flesh = ZGModContent.ResolveMaterial( ZGModAssets.MatFlesh );
		if ( !string.IsNullOrEmpty( sMdl ) && Organism.IsValid() )
		{
			void AddStump( bool cond, string parentBone, Vector3 mPos, Vector3 fPos )
			{
				if ( !cond ) return;
				var go = new GameObject( true, $"Stump_{parentBone}" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
				go.Tags.Add( "clothing" );
				var mr = go.AddComponent<ModelRenderer>();
				mr.RenderType = ModelRenderer.ShadowRenderType.Off;
				void ApplyStump( Model l, bool fromAsync )
				{
					mr.Model = l;
					ZGModContent.FixMissingMaterials( mr, false );
					if ( flesh is not null ) mr.MaterialOverride = flesh;
					else mr.Tint = new Color( 0.45f, 0.05f, 0.05f );
					if ( fromAsync ) UpdateTourniquetsAndStumps();
				}
				var mdl = ZGModContent.GetModelOrFallback( sMdl, null, l => { if ( mr.IsValid() ) ApplyStump( l, true ); }, out bool ok );
				if ( ok && mdl is not null ) ApplyStump( mdl, false );
				_stumpProps.Add( (go, mr, parentBone, IsFemaleModel ? fPos : mPos, new Angles( 0, 90, 0 ), 0.8f) );
			}
			AddStump( Organism.LArmAmputated, "ValveBiped.Bip01_L_UpperArm", new Vector3( 11, 0, -1 ), new Vector3( 11, 0.5f, -0.5f ) );
			AddStump( Organism.RArmAmputated, "ValveBiped.Bip01_R_UpperArm", new Vector3( 11, 0.5f, 0.5f ), new Vector3( 11, 0.5f, 0.5f ) );
			AddStump( Organism.LLegAmputated, "ValveBiped.Bip01_L_Thigh", new Vector3( 17.5f, 0, 0 ), new Vector3( 15.5f, 0, 0 ) );
			AddStump( Organism.RLegAmputated, "ValveBiped.Bip01_R_Thigh", new Vector3( 17.5f, 0, 0 ), new Vector3( 15.5f, 0, 0 ) );
		}
	}

	public void UpdateTourniquetsAndStumps()
	{
		bool hasAny = _tourniquetProps.Count > 0 || _stumpProps.Count > 0 || (Organism?.Handcuffed ?? false) || _handcuffsProp.IsValid();
		if ( !hasAny ) return;
		bool faked = Fake?.IsFaked == true;
		bool hide = !(Organism?.Alive ?? true);
		bool goPro = ZConVars.GoProMode && ZConVars.AllowGoPro;
		bool tpActive = ZConVars.ThirdPerson && _thirdPersonAimLerp > 0.9f;
		bool tpFake = ZConVars.ThirdPerson && !ZConVars.FirstPersonRagdoll && _thirdPersonAimLerp > 0.9f;
		bool isSpecFp = ZSpectator.LocalFirstPersonTarget == this;
		bool hideFpHead = isSpecFp || (IsLocalHuman && !goPro && (!faked ? !tpActive : (!tpFake && !(ZConVars.RagdollCombat && !ZConVars.FirstPersonRagdoll))));
		void SyncList( List<(GameObject Go, ModelRenderer Mr, string Bone, Vector3 Pos, Angles Ang, float Scale)> list, bool hideNeckFp )
		{
			for ( int i = 0; i < list.Count; i++ )
			{
				var (go, mr, bone, pos, ang, sc) = list[i];
				if ( !go.IsValid() ) continue;
				if ( hide || !mr.IsValid() || mr.Model is null || !TryGetBoneWorld( bone, out var bt, out _ ) )
				{
					go.Enabled = false;
					continue;
				}
				go.Enabled = true;
				mr.RenderType = (hideNeckFp && hideFpHead && ZBoneUtil.NameEquals( bone, "ValveBiped.Bip01_Neck1" ))
					? ModelRenderer.ShadowRenderType.ShadowsOnly
					: ModelRenderer.ShadowRenderType.Off;
				var b = bt.WithScale( 1f );
				go.WorldPosition = b.PointToWorld( pos );
				go.WorldRotation = b.Rotation * ang.ToRotation();
				go.WorldScale = sc;
			}
		}
		if ( _tourniquetProps.Count > 0 ) SyncList( _tourniquetProps, hideNeckFp: true );
		if ( _stumpProps.Count > 0 ) SyncList( _stumpProps, hideNeckFp: false );

		// 3D handcuffs prop bridged between R_Hand & L_Hand (standing & faked via live TryGetBoneWorld, weapon_hands_sh.lua:273-303)
		bool wantCuffs = !hide && HasGModBody && (Organism?.Handcuffed ?? false);
		if ( wantCuffs )
		{
			if ( !_handcuffsProp.IsValid() )
			{
				string cPath = ZGModContent.ResolvePath( "mount://gmod/models/weapons/spy/w_handcuffs.mdl.vmdl" );
				if ( !string.IsNullOrEmpty( cPath ) )
				{
					var cGo = new GameObject( true, "HandcuffsProp" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
					cGo.Tags.Add( "clothing" );
					var cMr = cGo.AddComponent<ModelRenderer>();
					cMr.RenderType = ModelRenderer.ShadowRenderType.Off;
					var cMdl = ZGModContent.GetModelOrFallback( cPath, null, loaded =>
					{
						if ( cMr.IsValid() ) { cMr.Model = loaded; ZGModContent.FixMissingMaterials( cMr, false ); UpdateTourniquetsAndStumps(); }
					}, out bool ok );
					if ( ok && cMdl is not null ) { cMr.Model = cMdl; ZGModContent.FixMissingMaterials( cMr, false ); }
					_handcuffsProp = cGo;
					_handcuffsMr = cMr;
				}
			}
			if ( _handcuffsProp.IsValid() )
			{
				var cMr = _handcuffsMr;
				if ( cMr.IsValid() && cMr.Model is not null
					&& TryGetBoneWorld( "ValveBiped.Bip01_R_Hand", out var rhTx, out _ )
					&& TryGetBoneWorld( "ValveBiped.Bip01_L_Hand", out var lhTx, out _ ) )
				{
					_handcuffsProp.Enabled = true;
					var diff = rhTx.Position - lhTx.Position;
					var cuffAng = diff.LengthSquared > 0.0001f
						? Rotation.LookAt( diff.Normal, Vector3.Up ).Angles()
						: rhTx.Rotation.Angles();
					cuffAng.roll = -rhTx.Rotation.Angles().pitch;
					var (cPos, cAng) = ZMath.LocalToWorld( new Vector3( -3.5f, 0f, 0f ), new Angles( 0f, 0f, -90f ), rhTx.Position, cuffAng );
					_handcuffsProp.WorldPosition = cPos;
					_handcuffsProp.WorldRotation = cAng.ToRotation();
					_handcuffsProp.WorldScale = 1f;
				}
				else
				{
					_handcuffsProp.Enabled = false;
				}
			}
		}
		else if ( _handcuffsProp.IsValid() )
		{
			_handcuffsProp.Enabled = false;
		}
	}

	private void UpdateBodyRenderType()
	{
		if ( !BodyRenderer.IsValid() ) return;
		bool faked = Fake.IsValid() && Fake.IsFaked;
		bool alive = Organism?.Alive ?? true;
		bool hide = faked || !alive;
		bool ragdollCombatPose = faked && ZConVars.RagdollCombat && alive;
		bool goPro = ZConVars.GoProMode && ZConVars.AllowGoPro;
		bool tpActive = ZConVars.ThirdPerson && _thirdPersonAimLerp > 0.9f;
		bool localFp = (IsLocalHuman || ZSpectator.LocalFirstPersonTarget == this) && !hide && !tpActive && !goPro;
		// Keep BodyRenderer ticking (hidden) while IsFaked && RagdollCombat so Retarget skeleton poses keep driving ragdoll limbs
		BodyRenderer.Enabled = !hide || ragdollCombatPose;
		if ( HasGModBody )
		{
			BodyRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			if ( BodyRenderer.SceneModel is not null ) BodyRenderer.SceneModel.RenderingEnabled = false;
			foreach ( var child in BodyRenderer.GameObject.Children )
				if ( child.IsValid() && child.Tags.Has( "clothing" ) ) child.Enabled = false;
			if ( GModBodyRenderer.IsValid() )
			{
				GModBodyRenderer.Enabled = !hide || ragdollCombatPose;
				GModBodyRenderer.RenderType = (ragdollCombatPose || (Retarget?.HasFpShadowProxy ?? false))
					? ModelRenderer.ShadowRenderType.Off
					: ModelRenderer.ShadowRenderType.On;
				if ( GModBodyRenderer.SceneModel is not null )
					GModBodyRenderer.SceneModel.RenderingEnabled = !hide;
			}
			UpdateBandageAndTeamOverlays();
			return;
		}
		if ( BodyRenderer.SceneModel is not null ) BodyRenderer.SceneModel.RenderingEnabled = !hide && !localFp;
		var rt = ragdollCombatPose
			? ModelRenderer.ShadowRenderType.Off
			: (localFp ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On);
		BodyRenderer.RenderType = rt;
		foreach ( var child in BodyRenderer.GameObject.Children )
		{
			if ( !child.Tags.Has( "clothing" ) ) continue;
			child.Enabled = !hide;
			var smr = child.GetComponent<SkinnedModelRenderer>( true );
			if ( smr.IsValid() ) smr.RenderType = rt;
		}
	}

	public void SetStandingVisible( bool visible )
	{
		if ( Controller.IsValid() )
		{
			if ( Controller.ColliderObject.IsValid() ) Controller.ColliderObject.Enabled = visible;
			if ( Controller.Body.IsValid() )
			{
				Controller.Body.MotionEnabled = visible;
				if ( !visible ) Controller.Body.Velocity = Vector3.Zero;
			}
			Controller.UseInputControls = visible && !IsBot;
		}
		UpdateBodyRenderType();
		UpdateArmorProps();
		UpdateAccessories();
		UpdateTourniquetsAndStumps();
	}

	private SceneTrace IgnoreSelf( SceneTrace tr )
	{
		tr = tr.IgnoreGameObjectHierarchy( GameObject );
		if ( Fake?.RagdollObject.IsValid() == true )
			tr = tr.IgnoreGameObjectHierarchy( Fake.RagdollObject );
		if ( Fake?.OldRagdollRenderer?.GameObject.IsValid() == true )
			tr = tr.IgnoreGameObjectHierarchy( Fake.OldRagdollRenderer.GameObject );
		return tr;
	}

	private int GetAmputationMask()
	{
		if ( !Organism.IsValid() ) return 0;
		return (Organism.LArmAmputated ? 1 : 0)
			| (Organism.RArmAmputated ? 2 : 0)
			| (Organism.LLegAmputated ? 4 : 0)
			| (Organism.RLegAmputated ? 8 : 0)
			| (Organism.HeadAmputated ? 16 : 0);
	}

	public void ApplyAmputationVisuals()
	{
		if ( !Organism.IsValid() ) return;
		_appliedAmputationMask = GetAmputationMask();
		if ( Retarget.IsValid() )
		{
			Retarget.AmpLArm = Organism.LArmAmputated;
			Retarget.AmpRArm = Organism.RArmAmputated;
			Retarget.AmpLLeg = Organism.LLegAmputated;
			Retarget.AmpRLeg = Organism.RLegAmputated;
			Retarget.AmpHead = Organism.HeadAmputated;
		}
		RebuildTourniquetsAndStumps();
		ApplyBandageMask();
		if ( !BodyRenderer.IsValid() ) return;
		void Shrink( string bone, bool amp )
		{
			var bo = ZBoneUtil.GetBoneObject( BodyRenderer, bone );
			if ( bo.IsValid() ) bo.WorldScale = amp ? new Vector3( 0.01f, 0.01f, 0.01f ) : Vector3.One;
		}
		Shrink( "arm_lower_L", Organism.LArmAmputated );
		Shrink( "arm_lower_R", Organism.RArmAmputated );
		Shrink( "leg_lower_L", Organism.LLegAmputated );
		Shrink( "leg_lower_R", Organism.RLegAmputated );
		Shrink( "head", Organism.HeadAmputated );
	}

	protected override void OnUpdate()
	{
		if ( IsAppearanceDirty() )
			RebuildClothing();
		else if ( _materialsRetryPending && GModBodyRenderer.IsValid() && GModBodyRenderer.Model is not null )
		{
			bool sceneReadyNow = !_hadGModSceneModel && GModBodyRenderer.SceneModel is not null;
			if ( sceneReadyNow || Time.Now >= _nextMaterialsRetryAt )
			{
				_hadGModSceneModel = GModBodyRenderer.SceneModel is not null;
				var (_, curIsClass, _) = ResolvePlayerModelPath( PlayerClass, SlugcatVariant, CitizenModelKey, DisguisedAsTraitor );
				Color curCol = PlayerData.IsValid() ? PlayerData.PlayerColor : new Color( 0.72f, 0.12f, 0.12f );
				bool ok = ApplyCitizenMaterials( GModBodyRenderer, CitizenModelKey, JacketKey, PantsKey, BootsKey, FacemapIndex, GloveIndex, curIsClass, PlayerClass, SlugcatVariant, curCol );
				_materialsRetryCount++;
				if ( ok || _materialsRetryCount >= 16 )
					_materialsRetryPending = false;
				else
					_nextMaterialsRetryAt = Time.Now + 0.25f;
			}
		}
		if ( _appliedBandageMask != BandagedMask )
			ApplyBandageMask();
		if ( _appliedTourniquetMask != TourniquetMask )
			RebuildTourniquetsAndStumps();
		int ampMask = GetAmputationMask();
		if ( _appliedAmputationMask != ampMask )
			ApplyAmputationVisuals();

		UpdateBodyRenderType();

		// Flashlight update (2H firearm suppression & attachment-light priority via ZInventory.CanUseHandheldFlashlight)
		if ( Flashlight.IsValid() )
		{
			Flashlight.Shadows = IsLocalHuman;
			bool on = FlashlightOn && (Inventory?.CanUseHandheldFlashlight() ?? false)
				&& (Organism?.Alive ?? false) && !(Organism?.Otrub ?? false) && !(Organism?.Handcuffed ?? false) && !(Organism?.LArmAmputated ?? false)
				&& !(Fake?.IsFaked ?? false) && PlayerClass is not (ZPlayerClassId.Combine or ZPlayerClassId.Furry);
			Flashlight.Enabled = on;
			if ( on )
			{
				var eye = GetEyeTransform();
				Flashlight.WorldPosition = eye.Position + eye.Forward * 6f;
				Flashlight.WorldRotation = eye.Rotation;
			}
		}

		// Keep PlayerController look & human.vmdl CitizenHoldTypes animator in sync for proxies / bots / non-GMod clients
		if ( Controller.IsValid() && BodyRenderer.IsValid() && BodyRenderer.Enabled )
		{
			if ( !IsLocalHuman )
				Controller.EyeAngles = SyncedEyeAngles.WithRoll( 0f );
			var def = Inventory?.ActiveDef;
			string ht = def?.Category switch
			{
				ZWeaponCategory.Pistol or ZWeaponCategory.Revolver => "pistol",
				ZWeaponCategory.Launcher => "rpg",
				ZWeaponCategory.Rifle or ZWeaponCategory.Carbine or ZWeaponCategory.SMG or ZWeaponCategory.Shotgun or ZWeaponCategory.Sniper or ZWeaponCategory.LMG => "shotgun",
				ZWeaponCategory.Melee => "melee_weapons",
				ZWeaponCategory.Grenade => "holditem",
				ZWeaponCategory.Hands => (Weapons?.FistsRaised ?? false) ? "melee_punch" : "none",
				null => "none",
				_ => "holditem"
			};
			int handedness = def?.Category switch
			{
				ZWeaponCategory.Melee or ZWeaponCategory.Grenade or ZWeaponCategory.Medicine or ZWeaponCategory.Consumable or ZWeaponCategory.Tool => 1,
				_ => 0
			};
			BodyRenderer.Animation.Parameters.TrySet( "holdtype", ht );
			BodyRenderer.Animation.Parameters.TrySet( "holdtype_handedness", handedness );
			bool effAim = EffectiveAiming;
			BodyRenderer.Animation.Parameters.TrySet( "holdtype_pose", (WeaponPosture == 2 && !effAim) ? 1f : 0f );
			BodyRenderer.Animation.Parameters.TrySet( "aim_body_weight", effAim ? 1f : 0.7f );
			if ( !HasGModBody )
			{
				var lookDir = (IsLocalHuman ? _eyeAngles : SyncedEyeAngles).WithRoll( 0f ).ToRotation().Forward;
				BodyRenderer.SetLookDirection( "aim_body", lookDir );
				BodyRenderer.SetLookDirection( "aim_head", lookDir );
				BodyRenderer.SetLookDirection( "aim_eyes", lookDir );
			}
			// Exact movement/sh_anims.lua NormAnimki playback rate boost
			if ( Controller.IsOnGround )
			{
				float v2 = Controller.Velocity.WithZ( 0f ).LengthSquared;
				BodyRenderer.PlaybackRate = v2 >= 110000f ? 1.4f : (v2 >= 77000f ? 1.2f : 1f);
			}
			else
			{
				BodyRenderer.PlaybackRate = 1f;
			}
		}

		if ( IsLocalHuman )
		{
			TickLocalInput();
			TickLocalCameraEffects();
			FlushClientInputPacket();
			if ( Time.Now >= _nextHoverUpdateAt )
			{
				_nextHoverUpdateAt = Time.Now + 0.05f;
				UpdateInteractionHover();
			}
		}

		if ( Networking.IsHost && PlayerData.IsValid() && Organism.IsValid() )
		{
			bool incap = Organism.Incapacitated || Organism.Otrub || Organism.Handcuffed;
			if ( PlayerData.IsIncapacitated != incap )
				PlayerData.IsIncapacitated = incap;
		}
	}

	// Single compact client -> host input packet (~33 Hz + instant on button / foley / loco changes).
	// Carries fresh eye aim so the host fires and rewinds with the exact click-time view angles.
	public void FlushClientInputPacket( bool force = false )
	{
		if ( !IsLocalHuman ) return;
		float now = Time.Now;
		uint buttons = NetInputButtons;
		Vector3 move = NetInputMove;
		Vector3 vel = SyncedVelocity;
		bool eyeChanged = MathF.Abs( ZMath.AngleDifference( _eyeAngles.pitch, _lastSentEyeAngles.pitch ) ) > 0.05f
			|| MathF.Abs( ZMath.AngleDifference( _eyeAngles.yaw, _lastSentEyeAngles.yaw ) ) > 0.05f
			|| MathF.Abs( ZMath.AngleDifference( _eyeAngles.roll, _lastSentEyeAngles.roll ) ) > 0.05f;
		bool eyeKeepalive = now - _lastEyeSendTime >= 0.25f;
		bool leanChanged = MathF.Abs( _localLean - _lastSentInputLean ) > 0.01f || (_localLean == 0f && _lastSentInputLean != 0f);
		bool lookChanged = MathF.Abs( _lookX - _lastSentInputLookX ) > 0.25f || MathF.Abs( _lookY - _lastSentInputLookY ) > 0.25f
			|| (_lookX == 0f && _lastSentInputLookX != 0f) || (_lookY == 0f && _lastSentInputLookY != 0f);
		bool velChanged = (vel - _lastSentInputVel).LengthSquared > 9f;
		bool moveChanged = (move - _lastSentInputMove).LengthSquared > 0.01f;
		bool buttonsChanged = buttons != _lastSentInputButtons;
		bool mustSend = force || _forceInputFlush || !_hasSentInputOnce || buttonsChanged || _pendingLeanFoley || _inputLocoDirty;
		if ( !mustSend )
		{
			if ( now - _lastInputPacketTime < 0.03f ) return;
			if ( !eyeChanged && !eyeKeepalive && !leanChanged && !lookChanged && !velChanged && !moveChanged ) return;
		}

		_forceInputFlush = false;
		_hasSentInputOnce = true;
		_lastInputPacketTime = now;
		_lastEyeSendTime = now;
		_lastSentEyeAngles = _eyeAngles;
		_lastSentInputButtons = buttons;
		_lastSentInputMove = move;
		_lastSentInputVel = vel;
		_lastSentInputLean = _localLean;
		_lastSentInputLookX = _lookX;
		_lastSentInputLookY = _lookY;
		bool foley = _pendingLeanFoley;
		bool foleyDir = _pendingLeanFoleyDir;
		_pendingLeanFoley = false;
		float landFall = _pendingLandFallSpeed;
		_pendingLandFallSpeed = 0f;
		_inputLocoDirty = false;
		int seq = ++_inputPacketSeq;

		if ( Networking.IsHost )
		{
			Server_ApplyClientInputPacket( seq, _eyeAngles, _localLean, _lookX, _lookY, move, vel, buttons, _pendingLocoDuck, _pendingLocoGround, _pendingLocoSwim, _pendingLocoClimb, landFall, foley, foleyDir );
			return;
		}
		ClientInputPacketRpc( seq, _eyeAngles, _localLean, _lookX, _lookY, move, vel, buttons, _pendingLocoDuck, _pendingLocoGround, _pendingLocoSwim, _pendingLocoClimb, landFall, foley, foleyDir );
	}

	private void TickLocalInput()
	{
		ZNotify.Prune();

		// Track chat close for 0.15s debounce so pressing Enter/ESC to close chat doesn't reopen menus
		if ( _wasChatOpen && !ChatInputOpen )
			_chatClosedAt = Time.Now;
		_wasChatOpen = ChatInputOpen;

		bool textEntryFocused = Sandbox.UI.InputFocus.Current is Sandbox.UI.TextEntry
			|| Sandbox.UI.InputFocus.Next is Sandbox.UI.TextEntry;
		bool chatJustClosed = Time.Now - _chatClosedAt < 0.15f;
		bool isOtrubNow = Organism.IsValid() && Organism.Otrub;
		bool isConsciousAlive = Organism.IsValid() && Organism.Alive && !Organism.Otrub;
		if ( isOtrubNow && !_wasOtrubUi )
		{
			GameMenuOpen = false;
			ChatInputOpen = false;
			_otrubKillHold = 0f;
			_otrubKillSent = false;
		}
		_wasOtrubUi = isOtrubNow;

		// Hold [K] (GiveUp) for 1.2s while unconscious (Otrub) to give up / kill self cleanly
		if ( isOtrubNow && Organism.IsValid() && Organism.Alive )
		{
			if ( !ChatInputOpen && !textEntryFocused && ZKeybinds.Down( "GiveUp" ) )
			{
				_otrubKillHold = MathF.Min( _otrubKillHold + Math.Clamp( Time.Delta, 0f, 0.1f ), 1.2f );
				OtrubKillHoldProgress = Math.Clamp( _otrubKillHold / 1.2f, 0f, 1f );
				if ( _otrubKillHold >= 1.2f && !_otrubKillSent )
				{
					_otrubKillSent = true;
					RequestKillSelfRpc();
				}
			}
			else
			{
				_otrubKillHold = MathF.Max( _otrubKillHold - Math.Clamp( Time.Delta, 0f, 0.1f ) * 2.5f, 0f );
				OtrubKillHoldProgress = Math.Clamp( _otrubKillHold / 1.2f, 0f, 1f );
				if ( _otrubKillHold <= 0.01f ) _otrubKillSent = false;
			}
		}
		else
		{
			_otrubKillHold = 0f;
			_otrubKillSent = false;
			OtrubKillHoldProgress = 0f;
		}
		if ( !isConsciousAlive )
		{
			InventoryMenuOpen = false;
			LootMenuOpen = false;
			LootingIsBody = false;
			BuyMenuOpen = false;
			TraitorPanelOpen = false;
			if ( RadialMenuOpen ) DismissRadialMenu();
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
			ActiveBombKeypad = null;
		}

		// TDM / Counter-Strike Buy Menu: Buy Zone + synced buy timer + auto-open after role intro + contextual [B] / backup [O]
		var gmLocal = ZGameManager.Current.IsValid() ? ZGameManager.Current : null;
		bool inTdmCs = gmLocal is not null && gmLocal.ModeId is ZGameModeId.TDM or ZGameModeId.CStrike;
		bool buyWindowOpen = inTdmCs && gmLocal.IsBuyWindowOpen;
		bool inBuyZone = inTdmCs && IsInBuyZone( gmLocal );
		bool introPlaying = Time.Now < RoleIntroUntil;
		bool canOpenBuyMenu = isConsciousAlive && buyWindowOpen && inBuyZone && !introPlaying;

		if ( BuyMenuOpen && !canOpenBuyMenu )
		{
			if ( isConsciousAlive && buyWindowOpen && !inBuyZone && !introPlaying )
				ZNotify.PushSystemChatLocal( "Left buy zone — Buy Menu closed.", ZNotifyTone.Info );
			BuyMenuOpen = false;
		}

		// Auto-open standalone Buy Menu once per TDM/CS round right after Role Intro finishes during Preparing freeze
		if ( canOpenBuyMenu && gmLocal.State == ZRoundState.Preparing && !CursorMenuOpen
			&& (_autoOpenedBuyRound != gmLocal.RoundCount || _autoOpenedBuyIntroNonce != RoleIntroNonce) )
		{
			_autoOpenedBuyRound = gmLocal.RoundCount;
			_autoOpenedBuyIntroNonce = RoleIntroNonce;
			BuyMenuOpen = true;
			GameMenuOpen = InventoryMenuOpen = LootMenuOpen = RadialMenuOpen = false;
			LootingIsBody = false;
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
		}

		_consumedBuyKeyThisTick = false;
		bool pressedBackupBuy = ZKeybinds.Pressed( "BuyMenu" );
		bool pressedContextualB = ZKeybinds.Pressed( "FireMode" );
		if ( !ChatInputOpen && !textEntryFocused && !chatJustClosed )
		{
			if ( BuyMenuOpen && (pressedBackupBuy || pressedContextualB) )
			{
				BuyMenuOpen = false;
				_consumedBuyKeyThisTick = true;
				if ( gmLocal is not null )
				{
					_autoOpenedBuyRound = gmLocal.RoundCount;
					_autoOpenedBuyIntroNonce = RoleIntroNonce;
				}
			}
			else if ( !BuyMenuOpen && inTdmCs && isConsciousAlive && !introPlaying )
			{
				if ( (pressedContextualB && canOpenBuyMenu) || pressedBackupBuy )
				{
					if ( canOpenBuyMenu )
					{
						BuyMenuOpen = true;
						GameMenuOpen = InventoryMenuOpen = LootMenuOpen = RadialMenuOpen = false;
						LootingIsBody = false;
						LootingTarget = null;
						LootingItems.Clear();
						LootingTitle = "";
						_autoOpenedBuyRound = gmLocal.RoundCount;
						_autoOpenedBuyIntroNonce = RoleIntroNonce;
						_consumedBuyKeyThisTick = true;
					}
					else if ( pressedBackupBuy )
					{
						ZNotify.PushSystemChatLocal( !buyWindowOpen ? "Buy time has ended!" : "You must be in the buy zone!", ZNotifyTone.Warn );
					}
				}
			}
		}

		// Admin Noclip hotkey: [P] (Noclip action) or [F2] when default — strictly admin-only!
		if ( ZGameManager.IsAdminUiAllowed() && !ChatInputOpen && !textEntryFocused && !chatJustClosed
			&& !GameMenuOpen && !BuyMenuOpen && !ZKeybinds.SuppressHotkeysNow
			&& (ZKeybinds.Pressed( "Noclip" ) || (!ZKeybinds.HasOverride( "Noclip" ) && Input.Keyboard.Pressed( "F2" ))) )
		{
			RequestToggleNoclipRpc();
		}

		// Admin Manual Spawn Point Editor hotkeys when Spawn Editor is active ([F6] Aim, [F7] Feet, [F8] Delete, [F9] Cycle, [F10] Undo)
		if ( ZConVars.SpawnEditorEnabled && ZGameManager.IsAdminUiAllowed() && isConsciousAlive
			&& !ChatInputOpen && !textEntryFocused && !chatJustClosed && !GameMenuOpen && !BuyMenuOpen && gmLocal is not null )
		{
			if ( Input.Keyboard.Pressed( "F6" ) )
			{
				var eye = GetEyeTransform();
				var tr = IgnoreSelf( Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 2400f ) )
					.WithoutTags( "player", "ragdoll", "corpse", "trigger", "effect", "pickup", "weapon", "localweapon" )
					.Run();
				var targetPos = tr.Hit ? tr.HitPosition + tr.Normal * 4f : (eye.Position + eye.Forward * 180f);
				gmLocal.RequestAddCustomSpawnRpc( (int)ZConVars.SpawnEditorKind, targetPos, LocalEyeAngles.yaw );
			}
			else if ( Input.Keyboard.Pressed( "F7" ) )
			{
				gmLocal.RequestAddCustomSpawnRpc( (int)ZConVars.SpawnEditorKind, WorldPosition, LocalEyeAngles.yaw );
			}
			else if ( Input.Keyboard.Pressed( "F8" ) )
			{
				var eye = GetEyeTransform();
				var tr = IgnoreSelf( Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 1400f ) )
					.WithoutTags( "player", "ragdoll", "corpse", "trigger", "effect", "pickup", "weapon", "localweapon" )
					.Run();
				var refPos = tr.Hit ? tr.HitPosition : WorldPosition;
				int filter = ZConVars.SpawnEditorFilterOnly ? (int)ZConVars.SpawnEditorKind : -1;
				gmLocal.RequestRemoveNearestCustomSpawnRpc( refPos, filter );
			}
			else if ( Input.Keyboard.Pressed( "F9" ) )
			{
				ZConVars.SpawnEditorKind = Input.Down( "Run" )
					? ZCustomSpawnStore.PrevKind( ZConVars.SpawnEditorKind )
					: ZCustomSpawnStore.NextKind( ZConVars.SpawnEditorKind );
				var meta = ZCustomSpawnStore.GetMeta( ZConVars.SpawnEditorKind );
				ZNotify.PushSystemChatLocal( $"Spawn Type: {meta.ShortLabel}", ZNotifyTone.Info );
			}
			else if ( Input.Keyboard.Pressed( "F10" ) )
			{
				gmLocal.RequestUndoLastCustomSpawnRpc();
			}
		}

		// Menu toggles (guarded against focused TextEntry inputs, Otrub blackout, keybind capture & chat-close debounce)
		if ( ZKeybinds.Pressed( "GameMenu" ) && !isOtrubNow && !ChatInputOpen && !textEntryFocused && !chatJustClosed )
		{
			GameMenuOpen = !GameMenuOpen;
			BuyMenuOpen = InventoryMenuOpen = LootMenuOpen = RadialMenuOpen = false;
			LootingIsBody = false;
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
		}
		if ( ZKeybinds.Pressed( "Inventory" ) && isConsciousAlive && !ChatInputOpen && !textEntryFocused && !chatJustClosed )
		{
			InventoryMenuOpen = !InventoryMenuOpen;
			GameMenuOpen = BuyMenuOpen = LootMenuOpen = RadialMenuOpen = false;
			LootingIsBody = false;
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
		}
		if ( ZKeybinds.Pressed( "Chat" ) && !GameMenuOpen && !BuyMenuOpen && !ChatInputOpen && !textEntryFocused && !chatJustClosed )
		{
			ChatInputOpen = true;
		}
		if ( Input.EscapePressed && !ZKeybinds.SuppressHotkeysNow )
		{
			if ( GameMenuOpen && textEntryFocused )
			{
				Sandbox.UI.InputFocus.Clear();
			}
			else if ( CursorMenuOpen || TraitorPanelOpen )
			{
				if ( RadialMenuOpen ) DismissRadialMenu();
				InventoryMenuOpen = LootMenuOpen = GameMenuOpen = BuyMenuOpen = ChatInputOpen = RtvMenuOpen = TraitorPanelOpen = false;
				LootingIsBody = false;
				LootingTarget = null;
				LootingItems.Clear();
				LootingTitle = "";
				ActiveBombKeypad = null;
				SelectorPreviewIndex = -1;
				_wheelGraceUntil = Time.Now + 0.08f;
			}
		}
		if ( Role == ZRole.Traitor && isConsciousAlive && !ChatInputOpen && !textEntryFocused && !chatJustClosed
			&& (ZKeybinds.Pressed( "TraitorPanel" ) || (!ZKeybinds.HasOverride( "TraitorPanel" ) && Input.Keyboard.Pressed( "F4" ))) )
		{
			TraitorPanelOpen = !TraitorPanelOpen;
		}

		bool radialKeyDown = ZKeybinds.Down( "RadialMenu" ) || DebugForceRadial;
		if ( !radialKeyDown ) _radialDismissedWhileHeld = false;
		bool canShowRadial = !GameMenuOpen && !BuyMenuOpen && !InventoryMenuOpen && !LootMenuOpen && !ChatInputOpen
			&& !ActiveBombKeypad.IsValid() && !RtvMenuOpen && !RoundEndMenuOpen
			&& (Organism?.Alive ?? false) && !(Organism?.Otrub ?? false);
		if ( !canShowRadial ) RadialSubmenuPinned = false;
		RadialMenuOpen = canShowRadial && ((radialKeyDown && !_radialDismissedWhileHeld) || RadialSubmenuPinned);
		Mouse.Visibility = (CursorMenuOpen || ZScoreboard.IsOpen || ZKeybinds.Down( "Score" )) ? MouseVisibility.Visible : MouseVisibility.Auto;

		// Exact Z-City mouse pipeline (CoolCamera, +altlook, VP3/VP4 drag, 6-DOF fake quat, bipod clamp)
		ZMath.UpdateFrameTime( Time.Delta );
		TickLocalLookInput();
		if ( IsNoclip ) TickNoclipFlight( Math.Clamp( Time.Delta, 0f, 0.05f ) );

		// Auto-close loot / bomb keypad if target becomes invalid, too far (unified 145u), faked target stood up, or player incapacitated
		bool localAlive = Organism.IsValid() && Organism.Alive && !Organism.Otrub;
		if ( LootingTarget is not null )
		{
			bool keepLoot = false;
			if ( localAlive && LootingTarget.IsValid() )
			{
				var myEye = GetEyeTransform().Position;
				var lCorpse = LootingTarget.GetComponent<ZCorpse>();
				var lLootProp = LootingTarget.GetComponent<ZLootProp>();
				var lPly = LootingTarget.GetComponent<ZPlayer>();
				if ( lCorpse.IsValid() && lCorpse.GetCenter().Distance( myEye ) <= 145f )
					keepLoot = true;
				else if ( lLootProp.IsValid() && !lLootProp.IsBroken && lLootProp.GetCenter().Distance( myEye ) <= 145f )
					keepLoot = true;
				else if ( lPly.IsValid() && lPly.Organism is { Alive: true } && lPly.Fake?.IsFaked == true && lPly.Fake.GetPelvisPosition().Distance( myEye ) <= 145f )
					keepLoot = true;
			}
			if ( !keepLoot )
			{
				LootingTarget = null;
				LootingItems.Clear();
				LootingTitle = "";
				LootingIsBody = false;
				LootMenuOpen = false;
			}
		}
		if ( ActiveBombKeypad is not null )
		{
			if ( !localAlive || !ActiveBombKeypad.IsValid() || ActiveBombKeypad.WorldPosition.Distance( GetEyeTransform().Position ) > 145f )
				ActiveBombKeypad = null;
		}

		if ( _localSuppressMouseOnClose )
		{
			_localSuppressMouseOnClose = false;
			if ( Input.Down( "attack1" ) ) _suppressAttack1UntilRelease = true;
			if ( Input.Down( "attack2" ) ) _suppressAttack2UntilRelease = true;
		}

		// Sync compact input flags (CursorMenuOpen blocks look/fire/wheel; Radial & Inventory/Loot keep WASD active!)
		if ( CursorMenuOpen || !localAlive )
		{
			if ( _localPrimaryHeld ) { _localPrimaryHeld = false; Weapons?.LocalPrimaryReleased(); }
			if ( _localSecondaryHeld ) { _localSecondaryHeld = false; Weapons?.LocalSecondaryReleased(); }
			SelectorPreviewIndex = -1;
			Input.ReleaseAction( "SlotPrev" );
			Input.ReleaseAction( "SlotNext" );
			_wheelGraceUntil = Time.Now + 0.08f;
			if ( !Input.Down( "attack1" ) ) _suppressAttack1UntilRelease = false;
			if ( !Input.Down( "attack2" ) ) _suppressAttack2UntilRelease = false;
			_wasLeaning = false;
			NetInputAttack1 = NetInputAttack2 = NetInputUse = NetInputReload = false;

			if ( localAlive && !KeyboardModalOpen )
			{
				NetInputMove = Input.AnalogMove;
				NetInputRun = Input.Down( "Run" );
				NetInputWalk = Input.Down( "Walk" );
				NetInputDuck = Input.Down( "Duck" );
				NetInputJump = Input.Down( "Jump" );
				if ( Controller.IsValid() )
					Controller.UseInputControls = !(Fake?.IsFaked == true && !ZConVars.RagdollCombat);
			}
			else
			{
				NetInputMove = Vector3.Zero;
				NetInputRun = NetInputWalk = NetInputDuck = NetInputJump = false;
				if ( Controller.IsValid() ) Controller.UseInputControls = false;
			}
			return;
		}

		// Clear click-suppression latches once buttons release
		if ( _suppressAttack1UntilRelease && !Input.Down( "attack1" ) ) _suppressAttack1UntilRelease = false;
		if ( _suppressAttack2UntilRelease && !Input.Down( "attack2" ) ) _suppressAttack2UntilRelease = false;

		// ---- Scroll wheel, ADS optic zoom, Hands carry distance, and Two-Step Weapon Selector ----
		// MUST run BEFORE assigning NetInputAttack1/2 & LocalPrimaryPressed so LMB confirm never fires and RMB cancel never snaps into ADS!
		bool fakedNow = Fake.IsValid() && Fake.IsFaked;
		if ( SelectorPreviewIndex >= 0 )
		{
			bool invChanged = !Inventory.IsValid() || Inventory.Revision != _selectorPreviewInvRev
				|| SelectorPreviewIndex >= Inventory.Items.Count
				|| !string.Equals( Inventory.Items[SelectorPreviewIndex]?.WeaponId, _selectorPreviewWeaponId, StringComparison.Ordinal );
			if ( invChanged || Time.Now >= ZWeaponController.SelectorShowUntil || (Organism?.Pain ?? 0f) > 100f || ZScoreboard.IsOpen || RoundEndMenuOpen || Inventory?.CanSelectIndex( SelectorPreviewIndex ) != true )
				SelectorPreviewIndex = -1;
		}

		// Handle two-step LMB confirm / RMB cancel BEFORE computing localAiming so RMB cancel suppresses ADS cleanly (#432 #21)
		if ( SelectorPreviewActive && !ZScoreboard.IsOpen && !RoundEndMenuOpen && Time.Now >= _wheelGraceUntil )
		{
			if ( Input.Pressed( "attack1" ) )
			{
				if ( SelectorPreviewIndex != (Inventory?.ActiveIndex ?? -1) )
				{
					if ( !Networking.IsHost )
						ZGModContent.PlayRandomMountedSound( ZGModAssets.ConfirmSpins, null, 0.35f, Game.Random.Float( 0.94f, 1.06f ) );
					RequestSelectIndexRpc( SelectorPreviewIndex );
				}
				else
					ZGModContent.PlayRandomMountedSound( ZGModAssets.ConfirmSpins, null, 0.35f, Game.Random.Float( 0.94f, 1.06f ) );
				SelectorPreviewIndex = -1;
				ZWeaponController.SelectorShowUntil = Time.Now + 0.2f;
				_suppressAttack1UntilRelease = true;
				_selectorConfirmGuardUntil = Time.Now + 0.2f;
				Input.ReleaseAction( "attack1" );
			}
			else if ( Input.Pressed( "attack2" ) )
			{
				SelectorPreviewIndex = -1;
				ZWeaponController.SelectorShowUntil = 0f;
				_suppressAttack2UntilRelease = true;
				Input.ReleaseAction( "attack2" );
			}
		}

		bool activeFirearm = Inventory?.ActiveDef is { IsFirearm: true };
		bool canPredictAim = activeFirearm
			&& !(Weapons?.IsReloading ?? false)
			&& !(Weapons?.IsSuiciding ?? false)
			&& !_suppressAttack2UntilRelease
			&& !KeyboardModalOpen
			&& !AnyMenuOpen
			&& Organism is { Alive: true, Otrub: false, Handcuffed: false }
			&& (!fakedNow || (Inventory.ActiveDef.WorkWithFake && (Weapons?.IsFakeWeaponInUse( this ) == true || Input.Down( "Use" ) || ZConVars.RagdollCombat || IsRestingBipod)));
		_predictedLocalAiming = Input.Down( "attack2" ) && canPredictAim;
		bool localAiming = EffectiveAiming;
		if ( SelectorPreviewIndex >= 0 && localAiming )
			SelectorPreviewIndex = -1;

		if ( !ZScoreboard.IsOpen && !RoundEndMenuOpen && Time.Now >= _wheelGraceUntil )
		{
			float wheelNotches = MathF.Abs( Input.MouseWheel.y ) > 0.01f
				? Input.MouseWheel.y
				: (Input.Pressed( "SlotPrev" ) ? 1f : Input.Pressed( "SlotNext" ) ? -1f : 0f);
			int wheelStep = wheelNotches > 0.01f ? -1 : (wheelNotches < -0.01f ? 1 : 0); // Up = prev (-1), Down = next (+1)
			bool wheelUsed = false;

			if ( localAiming )
			{
				// ALWAYS consume & drain wheel while aiming so fixed optics / irons / backup sights never fire buffered switches on RMB release
				wheelUsed = true;
				if ( MathF.Abs( wheelNotches ) > 0.01f )
				{
					if ( Weapons is { IsUsingOptic: true, HasVariableOptic: true, UsingBackupSight: false } )
						Weapons.AdjustOpticZoomSteps( wheelNotches );
					Input.MouseWheel = default;
					Input.ReleaseAction( "SlotPrev" );
					Input.ReleaseAction( "SlotNext" );
				}
			}
			else if ( Weapons is { HasPinnedCarry: true } && Inventory?.ActiveWeaponId == "weapon_hands_sh" && MathF.Abs( wheelNotches ) > 0.01f )
			{
				RequestAdjustCarryDistRpc( wheelNotches * 2f );
				wheelUsed = true;
			}

			bool canUseSelector = !localAiming && Time.Now >= RoleIntroUntil && (Organism?.Pain ?? 0f) <= 100f && Inventory.IsValid();
			if ( canUseSelector )
			{
				void StepSelectorTo( int targetIdx )
				{
					if ( ZConVars.FastSwitch )
					{
						if ( targetIdx != Inventory.ActiveIndex )
							RequestSelectIndexRpc( targetIdx );
						else
							ZGModContent.PlayRandomMountedSound( ZGModAssets.RifleSpins, null, 0.35f, Game.Random.Float( 0.96f, 1.04f ) );
						SelectorPreviewIndex = -1;
						ZWeaponController.SelectorShowUntil = Time.Now + 3.5f;
					}
					else
					{
						SelectorPreviewIndex = targetIdx;
						_selectorPreviewInvRev = Inventory.Revision;
						_selectorPreviewWeaponId = (targetIdx >= 0 && targetIdx < Inventory.Items.Count) ? (Inventory.Items[targetIdx]?.WeaponId ?? "") : "";
						ZWeaponController.SelectorShowUntil = Time.Now + 4.0f;
						ZGModContent.PlayRandomMountedSound( ZGModAssets.RifleSpins, null, 0.35f, Game.Random.Float( 0.96f, 1.04f ) );
					}
				}

				for ( int s = 1; s <= 6; s++ )
				{
					if ( !Input.Pressed( $"Slot{s}" ) ) continue;
					var matches = Inventory.GetSelectableIndicesInSlot( s - 1 );
					if ( matches.Count == 0 ) continue;
					int curRef = SelectorPreviewActive ? SelectorPreviewIndex : Inventory.ActiveIndex;
					int pos = matches.IndexOf( curRef );
					int targetIdx = pos >= 0 ? matches[(pos + 1) % matches.Count] : matches[0];
					StepSelectorTo( targetIdx );
					break;
				}

				if ( !wheelUsed && wheelStep != 0 )
				{
					var ordered = Inventory.GetOrderedSelectableIndices();
					if ( ordered.Count >= 1 )
					{
						int curRef = SelectorPreviewActive ? SelectorPreviewIndex : Inventory.ActiveIndex;
						int pos = ordered.IndexOf( curRef );
						int nextPos = pos < 0 ? 0 : (((pos + wheelStep) % ordered.Count) + ordered.Count) % ordered.Count;
						StepSelectorTo( ordered[nextPos] );
					}
				}
			}
		}

		bool blockAtk1 = ZScoreboard.IsOpen || RoundEndMenuOpen || _suppressAttack1UntilRelease || Time.Now < _selectorConfirmGuardUntil;
		bool blockAtk2 = ZScoreboard.IsOpen || RoundEndMenuOpen || _suppressAttack2UntilRelease;

		NetInputMove = Input.AnalogMove;
		NetInputAttack1 = !blockAtk1 && Input.Down( "attack1" );
		NetInputAttack2 = !blockAtk2 && Input.Down( "attack2" );
		NetInputUse = Input.Down( "Use" );
		NetInputRun = Input.Down( "Run" );
		NetInputWalk = Input.Down( "Walk" );
		NetInputDuck = Input.Down( "Duck" );
		NetInputJump = Input.Down( "Jump" );
		NetInputReload = ZKeybinds.Down( "Reload" );

		// Voluntary Fake toggle, Drop, Flashlight/TK Forgive, NVG/Radio, FireMode, MagCheck
		if ( ZKeybinds.Pressed( "Fake" ) ) RequestToggleFakeRpc();
		if ( ZKeybinds.Pressed( "Drop" ) ) RequestDropRpc();
		if ( ZKeybinds.Pressed( "Flashlight" ) )
		{
			if ( PlayerData.IsValid() && PlayerData.ForgivePromptUntil > Time.Now )
				RequestForgiveTkRpc();
			else
				RequestToggleFlashlightRpc();
		}
		if ( ZKeybinds.Pressed( "Radio" ) ) RequestToggleNvgOrRadioRpc();
		if ( ZKeybinds.Pressed( "FireMode" ) && !_consumedBuyKeyThisTick ) RequestCycleFireModeRpc();
		if ( ZKeybinds.Pressed( "CheckMag" ) ) RequestCheckMagRpc();
		// Immediate R reload (no 0.35s hold-R delay so continuous shotgun hold-R & instant bolt cycling work); Alt+R = disguise / mag-check
		if ( ZKeybinds.Pressed( "Reload" ) )
		{
			if ( Input.Down( "Walk" ) )
			{
				if ( PlayerData?.TraitorSubRole == ZTraitorSubRole.Infiltrator )
					RequestInfiltratorDisguiseRpc();
				else if ( Inventory?.ActiveDef is { IsFirearm: true } )
					RequestCheckMagRpc();
				else
				{
					Weapons?.PredictLocalReload();
					RequestReloadOrCycleRpc();
				}
			}
			else
			{
				Weapons?.PredictLocalReload();
				RequestReloadOrCycleRpc();
			}
		}
		bool fakedWithWeapon = fakedNow && (Inventory?.ActiveDef is { IsFirearm: true } or { Category: ZWeaponCategory.Melee });
		if ( fakedNow && EffectiveAiming && Weapons is { HasDualBackupSight: true } && Input.Pressed( "Jump" ) )
			Weapons.ToggleBackupSight();
		bool fakedLootCombo = fakedNow && !Input.Down( "attack1" ) && !Input.Down( "attack2" )
			&& Input.AnalogMove.LengthSquared < 0.01f
			&& !(Fake?.IsGrabbingLeft ?? false) && !(Fake?.IsGrabbingRight ?? false)
			&& Input.Down( "Use" ) && Input.Down( "Walk" ) && Input.Down( "Run" )
			&& (Input.Pressed( "Use" ) || Input.Pressed( "Walk" ) || Input.Pressed( "Run" ));
		if ( fakedLootCombo )
		{
			RequestLootOnlyRpc();
		}
		else if ( Input.Pressed( "Use" ) )
		{
			bool holdingRmb = Input.Down( "attack2" );
			if ( !fakedNow && holdingRmb && !string.IsNullOrEmpty( CurrentInteractHint ) && CurrentInteractHint.Contains( "Loot" ) )
				RequestLootOnlyRpc();
			else if ( !fakedNow && EffectiveAiming && Weapons is { HasDualBackupSight: true } )
				Weapons.ToggleBackupSight();
			else if ( Input.Down( "Run" ) && (PlayerData?.Profession is ZProfession.Doctor or ZProfession.Medic || (Organism?.IsDoctor ?? false)) )
				RequestDoctorInspectRpc();
			else if ( !fakedWithWeapon && !(Input.Down( "Walk" ) && PlayerData?.TraitorSubRole is ZTraitorSubRole.Infiltrator or ZTraitorSubRole.Assassin) )
				RequestUseInteractRpc( holdingRmb );
		}
		TickLocalRoleAbilities();
		if ( ZKeybinds.Pressed( "View" ) ) RequestLegKickRpc(); // X = quick leg kick while alive!
		if ( ZKeybinds.Pressed( "Posture" ) ) RequestChangePostureRpc( -1 );
		if ( ZKeybinds.Pressed( "Inspect" ) ) RequestInspectRpc();
		if ( ZKeybinds.Pressed( "Bipod" ) ) RequestToggleBipodRpc();

		// Optional custom quick-action keybinds (unbound by default; configured in [M] -> BINDS)
		if ( !ZScoreboard.IsOpen && !RoundEndMenuOpen && !ZKeybinds.SuppressHotkeysNow )
		{
			if ( ZKeybinds.Pressed( "UnloadAmmo" ) ) RequestUnloadRpc();
			if ( ZKeybinds.Pressed( "ResetPosture" ) ) RequestChangePostureRpc( 0 );
			if ( ZKeybinds.Pressed( "ToggleLaser" ) ) RequestToggleAttachmentRpc( 2 );
			if ( ZKeybinds.Pressed( "RollDrum" ) ) RequestRollRevolverDrumRpc();
			if ( ZKeybinds.Pressed( "PlayPhrase" ) ) RequestPlayPhraseRpc();
			if ( ZKeybinds.Pressed( "RandomGesture" ) ) RequestDoGestureRpc( ZQMenu.PickRandomGesture() );
			if ( ZKeybinds.Pressed( "Surrender" ) )
			{
				if ( Inventory?.ActiveDef?.Id != "weapon_hands_sh" ) RequestDropRpc();
				RequestDoGestureRpc( "surrender" );
			}
			if ( ZKeybinds.Pressed( "CheckVitals" ) ) RequestCheckSelfRpc();
			if ( ZKeybinds.Pressed( "Suicide" ) ) RequestSuicideRpc();
		}

		// Z/C default lean (rebindable via [M] -> BINDS). In fake, A/D lean only when the camera isn't following a physical roll.
		// No standing sideways wall-clamp (ZPlayer.Camera HullCheck prevents camera clipping without locking lean near doorframes)
		bool isRag = Fake.IsValid() && Fake.IsFaked && !Fake.IsUnfaking;
		bool leanWithMove = isRag && !ZConVars.RagdollCombat && !_floorRollSpine.HasValue;
		bool leanPos = (leanWithMove && Input.Down( "Right" )) || ZKeybinds.Down( "LeanRight" );
		bool leanNeg = (leanWithMove && Input.Down( "Left" )) || ZKeybinds.Down( "LeanLeft" );
		float wantLean = (leanPos && leanNeg) ? 0f : (leanPos ? 1.3f : (leanNeg ? -1.3f : 0f));
		bool leaningNow = leanPos ^ leanNeg;
		if ( leaningNow != _wasLeaning )
		{
			_wasLeaning = leaningNow;
			_pendingLeanFoley = true;
			_pendingLeanFoleyDir = leaningNow;
		}
		float leanRate = leaningNow ? 0.045f : 0.075f;
		_localLean = MathX.Lerp( _localLean, wantLean, ZMath.LerpFrameTime( leanRate, Math.Min( Time.Delta, 0.05f ) ) );
		if ( MathF.Abs( _localLean ) < 0.005f && !leaningNow ) _localLean = 0f;

		// Weapons 1P triggers (ignore clicks while Scoreboard / selector confirm guard is active)
		if ( !blockAtk1 && Input.Pressed( "attack1" ) ) { _localPrimaryHeld = true; Weapons?.LocalPrimaryPressed(); }
		if ( !blockAtk2 && Input.Pressed( "attack2" ) ) { _localSecondaryHeld = true; Weapons?.LocalSecondaryPressed(); }
		if ( Input.Released( "attack1" ) && _localPrimaryHeld ) { _localPrimaryHeld = false; Weapons?.LocalPrimaryReleased(); }
		if ( Input.Released( "attack2" ) && _localSecondaryHeld ) { _localSecondaryHeld = false; Weapons?.LocalSecondaryReleased(); }
	}

	private void TickLocalRoleAbilities()
	{
		AbilityPrompt = "";
		AbilityProgress = 0f;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || (Fake?.IsFaked ?? false) )
		{
			_abilityHold = 0f;
			return;
		}
		var sub = PlayerData?.TraitorSubRole ?? ZTraitorSubRole.Standard;
		bool altHeld = Input.Down( "Walk" );
		bool useHeld = Input.Down( "Use" );
		var eye = GetEyeTransform();

		if ( sub == ZTraitorSubRole.Infiltrator )
		{
			var tr = IgnoreSelf( Scene.Trace.Sphere( 6f, eye.Position, eye.Position + eye.Forward * 85f ) )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
			var target = tr.GameObject?.GetComponentInParent<ZPlayer>() ?? tr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
			var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
			if ( target.IsValid() && target != this && target.Organism is { Alive: true } )
			{
				bool fromBack = (target.Fake?.IsFaked ?? false) || Vector3.Dot( eye.Forward.WithZ( 0 ).Normal, target.SyncedEyeAngles.ToRotation().Forward.WithZ( 0 ).Normal ) > 0.2f;
				if ( fromBack )
				{
					AbilityPrompt = "HOLD [ALT+E] BREAK NECK";
					if ( altHeld && useHeld )
					{
						_abilityHold += Time.Delta;
						AbilityProgress = Math.Clamp( _abilityHold / 0.33f, 0f, 1f );
						if ( _abilityHold >= 0.33f && Time.Now >= _nextAbilityRpc )
						{
							_abilityHold = 0f;
							_nextAbilityRpc = Time.Now + 1.0f;
							RequestInfiltratorNeckSnapRpc();
						}
						return;
					}
				}
			}
			else if ( corpse.IsValid() && !corpse.HeadExploded )
			{
				AbilityPrompt = "[ALT+R] SWAP DISGUISE";
			}
		}
		else if ( sub == ZTraitorSubRole.Assassin )
		{
			var tr = IgnoreSelf( Scene.Trace.Sphere( 6f, eye.Position, eye.Position + eye.Forward * 90f ) )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
			var target = tr.GameObject?.GetComponentInParent<ZPlayer>();
			if ( target.IsValid() && target != this && target.Organism is { Alive: true } && target.Inventory?.ActiveWeaponId != "weapon_hands_sh" )
			{
				AbilityPrompt = "HOLD [ALT+E] DISARM";
				if ( altHeld && useHeld )
				{
					_abilityHold += Time.Delta;
					AbilityProgress = Math.Clamp( _abilityHold / 0.25f, 0f, 1f );
					if ( _abilityHold >= 0.25f && Time.Now >= _nextAbilityRpc )
					{
						_abilityHold = 0f;
						_nextAbilityRpc = Time.Now + 1.2f;
						RequestAssassinDisarmRpc();
					}
					return;
				}
			}
		}
		_abilityHold = 0f;
	}

	private static bool IsInteractiveObject( GameObject go )
	{
		if ( !go.IsValid() ) return false;
		return go.GetComponentInParent<ZWorldPickup>().IsValid()
			|| go.GetComponentInParent<ZDoor>() is { IsBroken: false }
			|| go.GetComponentInParent<ZBombEntity>().IsValid()
			|| go.GetComponentInParent<ZLootProp>() is { IsBroken: false }
			|| go.GetComponentInParent<ZCorpse>().IsValid()
			|| go.GetComponentInParent<ZRagdollBridge>().IsValid()
			|| go.GetComponentInParent<ZDoorWedge>().IsValid()
			|| go.GetComponentInParent<ZThrowableWeapon>().IsValid()
			|| go.GetComponentInParent<ZThrownMeleeProp>() is { IsLodged: true }
			|| go.GetComponentInParent<ZUnexplodedRocket>().IsValid()
			|| go.GetComponentInParent<ZThrownGrenade>().IsValid()
			|| go.GetComponentInParent<ZPlacedExplosive>() is { WeaponId: "weapon_claymore", MotionSensorEnabled: false };
	}

	private SceneTraceResult TraceInteract( Transform eye, float maxDist = 95f )
	{
		var ray = IgnoreSelf( Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * maxDist ) )
			.WithoutTags( "effect", "trigger" ).Run();
		if ( ray.Hit && IsInteractiveObject( ray.GameObject ) )
			return ray;
		// Bounded 4u sphere fallback up to the ray hit point so small floor pickups/ammo are easy to grab without reaching through walls
		float maxSphereDist = ray.Hit ? MathF.Max( ray.Distance, 1f ) : maxDist;
		var sph = IgnoreSelf( Scene.Trace.Sphere( 4f, eye.Position, eye.Position + eye.Forward * maxSphereDist ) )
			.WithoutTags( "effect", "trigger" ).Run();
		if ( sph.Hit && IsInteractiveObject( sph.GameObject ) )
			return sph;
		return ray;
	}

	private void UpdateInteractionHover()
	{
		CurrentInteractHint = "";
		CurrentTargetName = "";
		CurrentTargetAlpha = 1f;
		if ( CursorMenuOpen || !(Organism?.Alive ?? false) || (Organism?.Otrub ?? false) ) return;
		var eye = GetEyeTransform();
		bool isDoc = PlayerData?.Profession is ZProfession.Doctor or ZProfession.Medic || (Organism?.IsDoctor ?? false);
		bool faked = Fake.IsValid() && Fake.IsFaked;
		bool fakedWep = faked && (Inventory?.ActiveDef is { IsFirearm: true } or { Category: ZWeaponCategory.Melee });
		var tr = TraceInteract( eye, 95f );

		if ( tr.Hit )
		{
			var pickup = tr.GameObject?.GetComponentInParent<ZWorldPickup>();
			if ( pickup.IsValid() )
			{
				if ( !fakedWep )
				{
					var actItem = Inventory?.ActiveItem;
					var pDef = pickup.Kind == "weapon" ? ZWeaponDatabase.Get( pickup.ItemId ) : null;
					bool holdingKcn = actItem is { WeaponId: "weapon_traitor_poison_consumable", MedPool: > 0f };
					bool canSpike = holdingKcn && pDef is not null
						&& (pDef.Category is ZWeaponCategory.Consumable or ZWeaponCategory.Medicine
							|| pDef.Id is "weapon_bigbandage_sh" or "weapon_painkillers_tpik" or "weapon_bigconsumable_tpik" or "weapon_smallconsumable_tpik" or "weapon_hg_mug");
					CurrentInteractHint = canSpike
						? $"[LMB] Poison {pickup.DisplayName} (KCN) · [E] Pick up"
						: $"[E] Pick up {pickup.DisplayName}";
				}
				return;
			}

			var door = tr.GameObject?.GetComponentInParent<ZDoor>();
			if ( door.IsValid() && !door.IsBroken )
			{
				if ( !fakedWep )
				{
					CurrentInteractHint = door.IsJammed
						? "[JAMMED] Door (Kick [X] or Breach)"
						: (door.IsLocked ? "[LOCKED] Door (Kick [X] or Breach)" : (door.IsOpen ? "[E] Close Door" : "[E] Open Door"));
				}
				return;
			}

			var bomb = tr.GameObject?.GetComponentInParent<ZBombEntity>();
			if ( bomb.IsValid() )
			{
				if ( !faked ) CurrentInteractHint = bomb.IsPlanted ? "[E] Enter Defuse PIN" : "[E] Plant / Arm Bomb";
				return;
			}

			var wedge = tr.GameObject?.GetComponentInParent<ZDoorWedge>();
			if ( wedge.IsValid() ) { if ( !fakedWep ) CurrentInteractHint = "[E] Recover Door Wedge"; return; }

			var throwable = tr.GameObject?.GetComponentInParent<ZThrowableWeapon>();
			if ( throwable.IsValid() )
			{
				if ( !fakedWep )
				{
					string tName = ZWeaponDatabase.Get( throwable.WeaponId )?.Name ?? throwable.WeaponId;
					CurrentInteractHint = (throwable.IsLodged && throwable.LodgedTargetId != Guid.Empty)
						? $"[E] Pull out {tName}"
						: $"[E] Pick up {tName}";
				}
				return;
			}

			var thrownMelee = tr.GameObject?.GetComponentInParent<ZThrownMeleeProp>();
			if ( thrownMelee.IsValid() && thrownMelee.IsLodged )
			{
				if ( !fakedWep )
				{
					string mName = ZWeaponDatabase.Get( thrownMelee.WeaponId )?.Name ?? thrownMelee.WeaponId;
					CurrentInteractHint = thrownMelee.LodgedTargetId != Guid.Empty
						? $"[E] Pull out {mName}"
						: $"[E] Pick up {mName}";
				}
				return;
			}

			var dud = tr.GameObject?.GetComponentInParent<ZUnexplodedRocket>();
			if ( dud.IsValid() ) { if ( !fakedWep ) CurrentInteractHint = "[E] Disarm Unexploded Rocket"; return; }

			var liveNade = tr.GameObject?.GetComponentInParent<ZThrownGrenade>();
			if ( liveNade.IsValid() ) { if ( !fakedWep ) CurrentInteractHint = "[LIVE] [E] Pick up Grenade"; return; }

			var claymore = tr.GameObject?.GetComponentInParent<ZPlacedExplosive>();
			if ( claymore.IsValid() && claymore.WeaponId == "weapon_claymore" && !claymore.MotionSensorEnabled )
			{
				if ( !fakedWep ) CurrentInteractHint = "[E] Arm Claymore Sensor";
				return;
			}

			var lootProp = tr.GameObject?.GetComponentInParent<ZLootProp>();
			if ( lootProp.IsValid() && !lootProp.IsBroken )
			{
				CurrentInteractHint = faked ? "[E+SHIFT+ALT] Loot Container" : "[E] / [RMB+E] Loot Container";
				return;
			}

			var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
			if ( corpse.IsValid() )
			{
				string lootKey = faked ? "[E+SHIFT+ALT]" : "[E]";
				CurrentInteractHint = isDoc
					? $"{lootKey} Loot Corpse  |  [SHIFT+E] Medical Inspect  |  [RMB+R] Check Pulse"
					: $"{lootKey} Loot Corpse  |  [RMB+R] Check Pulse";
				CurrentTargetName = corpse.IdentityHidden ? "Unknown" : corpse.RpName;
				CurrentTargetColor = Color.Gray;
				CurrentTargetAlpha = Math.Clamp( 1f - tr.Distance / 95f, 0.2f, 1f );
				return;
			}

			var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
			if ( bridge.IsValid() && bridge.OwnerPlayer.IsValid() && bridge.OwnerPlayer != this && bridge.OwnerPlayer.Organism is { Alive: true } )
			{
				string lootKey = faked ? "[E+SHIFT+ALT]" : "[E]";
				CurrentInteractHint = isDoc
					? $"{lootKey} Loot  |  [SHIFT+E] Medical Inspect  |  [RMB+R] Pulse  |  [RMB+LMB] CPR"
					: $"{lootKey} Loot  |  [RMB+R] Check Pulse  |  [RMB+LMB] CPR";
				CurrentTargetName = (bridge.OwnerPlayer.Armor?.HidesIdentity ?? false) ? "Unknown" : bridge.OwnerPlayer.RpName;
				CurrentTargetColor = ZMath.RoleColor( ZRole.Innocent );
				CurrentTargetAlpha = Math.Clamp( 1f - tr.Distance / 95f, 0.2f, 1f );
				return;
			}
		}

		// Target ID for close players up to 85u (cl_hud.lua target ID distance + distance alpha fade, hidden behind masks)
		var otherTr = IgnoreSelf( Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * 85f ) )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		var other = otherTr.GameObject?.GetComponentInParent<ZPlayer>()
			?? otherTr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		if ( other.IsValid() && other != this )
		{
			CurrentTargetName = (other.Armor?.HidesIdentity ?? false) ? "Unknown" : other.RpName;
			bool showTeam = ZGameManager.Current?.ModeId is not (ZGameModeId.Homicide or ZGameModeId.HomicideFear);
			bool bothTraitor = Role == ZRole.Traitor && other.Role == ZRole.Traitor;
			CurrentTargetColor = bothTraitor ? Color.Red : (showTeam ? ZMath.TeamColor( other.Team ) : Color.White);
			CurrentTargetAlpha = Math.Clamp( 1f - otherTr.Distance / 85f, 0.1f, 1f );
			if ( isDoc && otherTr.Distance <= 85f )
				CurrentInteractHint = "[SHIFT+E] Medical Inspect";
		}

		if ( string.IsNullOrEmpty( CurrentInteractHint ) && !fakedWep && Inventory?.ActiveWeaponId == "weapon_traitor_poison3" )
			CurrentInteractHint = "[LMB] Place HCN Cyanide Canister (10s delay)";
	}

	public Transform GetEyeTransform()
	{
		var ang = IsLocalHuman ? _eyeAngles : SyncedEyeAngles;
		if ( Fake.IsValid() && Fake.IsFaked )
			return new Transform( GetFakeEyesTransform().Position, IsLocalHuman ? LocalEyeRotation : SyncedEyeAngles.ToRotation() );
		if ( HasGModBody && Retarget.IsValid() )
			return new Transform( GetHgEyePos( ang ), ang.ToRotation() );
		float hOff = Application.IsDedicatedServer ? (IsCrouching ? 38f : 64f) : MathX.Lerp( 64f, 38f, _duckFraction );
		var rot = ang.ToRotation();
		var leanOffset = rot.Right * ((IsLocalHuman ? _localLean : LeanAmount) * 11f);
		return new Transform( WorldPosition + Vector3.Up * hOff + leanOffset, rot );
	}

	public Vector3 GetHeadUpVector()
	{
		// Exact ZFakeRagdoll nose/face forward axis: face-up supine -> >0.25f; standing -> Zero (ZOrganism.cs:548)
		if ( Fake.IsValid() && Fake.IsFaked )
			return Fake.GetHeadTransform().Rotation.Forward;
		return Vector3.Zero;
	}

	void Component.ICollisionListener.OnCollisionStart( Collision collision )
	{
		// Standing prop & ragdoll collision knockdown (fake/sv_input.lua:60-115)
		if ( !Networking.IsHost || !Organism.IsValid() || !Organism.Alive || Organism.BerserkActive ) return;
		if ( Fake?.IsFaked == true ) return;
		var otherBody = collision.Other.Body;
		var otherGo = collision.Other.GameObject;
		if ( otherBody is null || otherBody.BodyType != PhysicsBodyType.Dynamic || !otherGo.IsValid() ) return;
		if ( otherGo.Root == GameObject.Root ) return;
		if ( otherGo.Tags.Has( "player" ) || otherGo.Tags.Has( "pickup" ) || otherGo.Tags.Has( "effect" ) || otherGo.Tags.Has( "trigger" ) ) return;

		float otherSpeed = otherBody.Velocity.Length;
		if ( otherSpeed < 50f ) return;

		bool isRagdoll = otherGo.Tags.Has( "ragdoll" ) || otherGo.Tags.Has( "corpse" )
			|| otherGo.GetComponentInParent<ZRagdollBridge>().IsValid()
			|| otherGo.GetComponentInParent<ZCorpse>().IsValid();
		float mass = MathF.Max( otherBody.Mass, 1f );
		float needed = isRagdoll ? 200f : 4000f;
		float force = otherSpeed * (mass / 24f);
		if ( force > needed )
		{
			Organism.LightStunPlayer( MathF.Min( force / needed, 4f ) );
			return;
		}
		float impactSpeed = MathF.Max( MathF.Abs( collision.Contact.NormalSpeed ), collision.Contact.Speed.Length );
		if ( !isRagdoll && mass > 20f && impactSpeed > MathF.Max( 700f - mass, 200f ) )
			Organism.LightStunPlayer( 2f );
	}

	public Vector3 GetVelocity()
	{
		if ( Fake.IsValid() && Fake.IsFaked && Fake.RagdollPhysics.IsValid() ) return Fake.GetPelvisVelocity();
		return Controller.IsValid() ? Controller.Velocity : Vector3.Zero;
	}

	public float GetTotalWeight() => (Inventory?.TotalWeight() ?? 0f) + (Armor?.TotalWeight() ?? 0f);

	public void Notify( string text, ZNotifyTone tone = ZNotifyTone.Neutral, float duration = 4.5f, string key = null, float cooldown = 0f )
	{
		if ( IsBot || string.IsNullOrEmpty( text ) ) return;
		if ( Organism.IsValid() && (!Organism.Alive || Organism.Otrub) ) return;
		if ( Networking.IsHost )
		{
			if ( IsLocalHuman ) ZNotify.PushLocal( text, tone, duration, key, cooldown );
			else NotifyOwnerRpc( text, (int)tone, duration, key ?? "", cooldown );
		}
		else if ( IsLocalHuman )
		{
			ZNotify.PushLocal( text, tone, duration, key, cooldown );
		}
	}

	public void ChatNotice( string text, ZNotifyTone tone = ZNotifyTone.Neutral, bool silent = true, string key = null, float cooldown = 0f )
	{
		if ( IsBot || string.IsNullOrEmpty( text ) ) return;
		if ( Networking.IsHost )
		{
			if ( IsLocalHuman ) ZNotify.PushSystemChatLocal( text, tone, silent, key, cooldown );
			else ChatNoticeOwnerRpc( text, (int)tone, silent, key ?? "", cooldown );
		}
		else if ( IsLocalHuman )
		{
			ZNotify.PushSystemChatLocal( text, tone, silent, key, cooldown );
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}
	[Rpc.Owner] private void NotifyOwnerRpc( string text, int tone, float duration, string key, float cooldown ) => ZNotify.PushLocal( text, (ZNotifyTone)tone, duration, string.IsNullOrEmpty( key ) ? null : key, cooldown );
	[Rpc.Owner] private void ChatNoticeOwnerRpc( string text, int tone, bool silent, string key, float cooldown ) => ZNotify.PushSystemChatLocal( text, (ZNotifyTone)tone, silent, string.IsNullOrEmpty( key ) ? null : key, cooldown );
	[Rpc.Owner] private void ClearNotificationsRpc() => ZNotify.Clear();
	[Rpc.Owner] private void PlayFlatlineRpc() => ZMath.PlaySound2D( ZSounds.Flatline, 0.35f );
	[Rpc.Owner] public void AddCameraPunchRpc( Angles punch ) => AddCameraPunch( punch );
	[Rpc.Owner]
	public void ShowRoleIntroRpc( int role, int sub, int prof, string words, int modeInt = -1, int homicideSubInt = -1, int defenseSubInt = -1, int teamInt = -1, int cstrikeRound = 0 )
	{
		if ( Application.IsDedicatedServer ) return;

		StopRoleIntroAudio( 0.12f );

		RoleIntroRole = (ZRole)role;
		RoleIntroSub = (ZTraitorSubRole)sub;
		RoleIntroProf = (ZProfession)prof;
		RoleIntroWords = words ?? "";

		var gm = ZGameManager.Current;
		var mode = modeInt >= 0 && Enum.IsDefined( typeof( ZGameModeId ), modeInt )
			? (ZGameModeId)modeInt
			: (gm?.ModeId ?? ZGameModeId.Homicide);
		var hsub = homicideSubInt >= 0 && Enum.IsDefined( typeof( ZHomicideSubMode ), homicideSubInt )
			? (ZHomicideSubMode)homicideSubInt
			: (gm?.HomicideSubMode ?? ZHomicideSubMode.Standard);
		var dsub = defenseSubInt >= 0 && Enum.IsDefined( typeof( ZDefenseSubMode ), defenseSubInt )
			? (ZDefenseSubMode)defenseSubInt
			: (gm?.DefenseSubMode ?? ZDefenseSubMode.Standard);
		var team = teamInt >= 0 && Enum.IsDefined( typeof( ZTeam ), teamInt )
			? (ZTeam)teamInt
			: Team;

		RoleIntroMode = mode;
		RoleIntroHomicideSub = hsub;
		RoleIntroDefenseSub = dsub;
		RoleIntroCStrikeRound = cstrikeRound;
		RoleIntroModeTitle = ZMath.GameModeIntroTitle( mode, hsub, dsub, cstrikeRound );
		RoleIntroUntil = Time.Now + (mode == ZGameModeId.ScugArena ? 7.5f : 6.5f);
		RoleIntroNonce++;

		// Strict 1-to-1 GMod Z-City Lua mode intro audio mapping (null = intentionally silent, never fall back to Homicide psycho!)
		string snd = ResolveModeIntroSound( mode, hsub, team );
		if ( !string.IsNullOrEmpty( snd ) )
			PlayRoleIntroSound( snd );
	}

	private static string ResolveModeIntroSound( ZGameModeId mode, ZHomicideSubMode hsub, ZTeam team )
	{
		if ( mode == ZGameModeId.Homicide )
		{
			return hsub switch
			{
				ZHomicideSubMode.WildWest => ZGModAssets.SndWildWest,
				ZHomicideSubMode.SuicideLunatic => ZGModAssets.SndJihad,
				ZHomicideSubMode.StateOfEmergency => ZGModAssets.SndDisaster,
				ZHomicideSubMode.GunFreeZone => ZGModAssets.SndPanic,
				ZHomicideSubMode.SuperMario => ZGModAssets.SndPsycho,
				ZHomicideSubMode.Fear => ZGModAssets.SndShining,
				_ => Game.Random.Int( 0, 1 ) == 0 ? ZGModAssets.SndPsycho : ZGModAssets.SndShining
			};
		}

		return mode switch
		{
			ZGameModeId.HomicideFear => ZGModAssets.SndShining,
			ZGameModeId.Coop or ZGameModeId.HL2DM => ZGModAssets.SndHl2Mode,
			ZGameModeId.DM => ZGModAssets.SndDeathmatch,
			ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.Defense => "mount://gmod/sound/csgo_round.wav.vsnd",
			ZGameModeId.Riot => "mount://gmod/sound/zbattle/riot.wav.vsnd",
			ZGameModeId.GangWars => "mount://gmod/sound/music_themes/ghetto_start.wav.vsnd",
			ZGameModeId.CrisisResponse => team == ZTeam.Terrorist
				? "mount://gmod/sound/zbattle/criresp/barricadedsuspectstart.mp3.vsnd"
				: "mount://gmod/sound/snd_jack_hmcd_policesiren.wav.vsnd",
			ZGameModeId.Pathowogen => "mount://gmod/sound/zbattle/hellyeah.mp3.vsnd",
			ZGameModeId.Superfighters or ZGameModeId.ScugArena or ZGameModeId.Sandbox => null,
			_ => null
		};
	}

	private static void PlayRoleIntroSound( string canonical )
	{
		int gen = _roleIntroSoundGen;
		var handle = ZGModContent.TryPlayMountedSound2DHandle( canonical, 0.52f, 1f );
		if ( handle.IsValid() )
		{
			_activeRoleIntroSound = handle;
			return;
		}
		_ = PlayRoleIntroSoundAsync( canonical, gen );
	}

	private static async Task PlayRoleIntroSoundAsync( string canonical, int gen )
	{
		var handle = await ZGModContent.LoadAndPlayMountedSound2DAsync( canonical, 0.52f, 1f, () => _roleIntroSoundGen == gen && Time.Now < RoleIntroUntil );
		if ( !handle.IsValid() ) return;
		if ( _roleIntroSoundGen != gen || Time.Now >= RoleIntroUntil )
		{
			try { handle.Stop( 0.1f ); } catch { }
			return;
		}
		_activeRoleIntroSound = handle;
	}
	[Rpc.Owner] public void TriggerFearBlackoutRpc( float duration ) => FearBlackoutUntil = MathF.Max( FearBlackoutUntil, Time.Now + duration );
	[Rpc.Owner] public void AddMusicPanicRpc( float amount ) => ZDynamicMusic.AddPanic( amount );
	[Rpc.Broadcast]
	public void BroadcastGestureAnimRpc( string seqName )
	{
		if ( !Application.IsDedicatedServer && Retarget.IsValid() && !string.IsNullOrEmpty( seqName ) )
			Retarget.TriggerGesture( seqName );
	}
	[Rpc.Broadcast]
	private void PlayGlobalOrLocalSoundRpc( string canonical, Vector3 pos, float vol ) => ZGModContent.TryPlayMountedSound( canonical, pos, vol, Game.Random.Float( 0.94f, 1.06f ) );

	[Rpc.Broadcast]
	private void PlaySlugcatWawRpc( Vector3 pos ) => ZGModContent.PlayRandomMountedSound( ZGModAssets.SlugcatWaw, pos, 0.85f, Game.Random.Float( 0.92f, 1.12f ) );

	[Rpc.Broadcast]
	private void PlayGestureFoleyRpc( Vector3 pos ) => ZGModContent.PlayRandomMountedSound( ZGModAssets.ClothesFoley, pos, 0.55f, Game.Random.Float( 0.9f, 1.1f ) );
	[Rpc.Owner] private void OpenLootUiRpc( Guid targetId, string title, string itemsJson, bool openMenu, bool isBody )
	{
		var found = Scene.Directory.FindByGuid( targetId );
		if ( !found.IsValid() )
		{
			if ( LootingTarget?.Id == targetId )
			{
				LootingTarget = null;
				LootingItems.Clear();
				LootingTitle = "";
				LootingIsBody = false;
				LootMenuOpen = false;
			}
			return;
		}
		if ( !openMenu && (!LootingTarget.IsValid() || LootingTarget.Id != targetId || !LootMenuOpen) )
			return;
		LootingTarget = found;
		LootingTitle = title;
		LootingIsBody = isBody;
		LootingItems = Json.Deserialize<List<ZLootItem>>( itemsJson ) ?? new();
		if ( openMenu )
		{
			InventoryMenuOpen = GameMenuOpen = BuyMenuOpen = RadialMenuOpen = false;
			LootMenuOpen = true;
		}
	}

	[Rpc.Owner] private void CloseLootUiRpc( Guid targetId )
	{
		if ( LootingTarget?.Id == targetId )
		{
			LootingTarget = null;
			LootingItems.Clear();
			LootingTitle = "";
			LootingIsBody = false;
			LootMenuOpen = false;
		}
	}

	[Rpc.Broadcast]
	private void PlayFlashlightClickRpc( Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !ZGModContent.TryPlayMountedSound( "mount://gmod/sound/items/flashlight1.wav.vsnd", pos, 0.55f, Game.Random.Float( 0.95f, 1.05f ) ) )
			ZMath.PlaySound3D( ZSounds.SafetyClick, pos, 0.45f );
	}
	[Rpc.Broadcast] private void BroadcastLeanFoleyRpc( bool leaningIn, bool hasArmor )
	{
		if ( Application.IsDedicatedServer ) return;
		string foley = hasArmor
			? $"mount://gmod/sound/weapons/universal/uni_crawl_{(leaningIn ? "l" : "r")}_0{Game.Random.Int( 1, 6 )}.wav.vsnd"
			: $"mount://gmod/sound/player/clothes_generic_foley_0{(leaningIn ? "4" : "1")}.wav.vsnd";
		var foleyPos = Fake.IsValid() && Fake.IsFaked ? Fake.GetPelvisPosition() : WorldPosition + Vector3.Up * 42f;
		ZGModContent.TryPlayMountedSound( foley, foleyPos, hasArmor ? 0.22f : 0.16f, leaningIn ? Game.Random.Float( 1.0f, 1.1f ) : Game.Random.Float( 0.9f, 1.0f ), 450f );
	}
	private static string SanitizeRpName( string raw, bool isFemale )
	{
		if ( string.IsNullOrWhiteSpace( raw ) ) return ZAppearanceDatabase.RandomRpName( isFemale );
		var sb = new System.Text.StringBuilder( 25 );
		bool lastSpace = true;
		foreach ( char c in raw.Trim() )
		{
			bool isLatin = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
			bool isCyrillic = (c >= '\u0410' && c <= '\u044F') || c == '\u0401' || c == '\u0451';
			if ( isLatin || isCyrillic || c == '-' || c == '\'' )
			{
				sb.Append( c );
				lastSpace = false;
			}
			else if ( c == ' ' && !lastSpace )
			{
				sb.Append( ' ' );
				lastSpace = true;
			}
			if ( sb.Length >= 25 ) break;
		}
		string clean = sb.ToString().Trim();
		return clean.Length >= 2 ? clean : ZAppearanceDatabase.RandomRpName( isFemale );
	}

	private static string SanitizeAccessoryId( string id )
	{
		if ( string.IsNullOrWhiteSpace( id ) || string.Equals( id, "none", StringComparison.OrdinalIgnoreCase ) ) return "";
		var def = ZGModCatalog.GetAccessory( id );
		if ( def is null || def.DisallowInEditor ) return "";
		return def.Id;
	}

	[Rpc.Broadcast]
	private void BroadcastKickAnimRpc( string seqName, float speedMul )
	{
		if ( !Application.IsDedicatedServer && Retarget.IsValid() )
			Retarget.TriggerKick( seqName, speedMul );
	}

	[Rpc.Broadcast]
	private void BroadcastKickSoundRpc( int kind, Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		switch ( kind )
		{
			case 0: // Windup cloth rustle
				ZGModContent.PlayRandomMountedSound( ZGModAssets.ClothesFoley, pos, 0.62f, Game.Random.Float( 0.94f, 1.06f ), 700f );
				break;
			case 1: // Kick swing whoosh (player/shove_01..05.wav)
				if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/player/shove_0{Game.Random.Int( 1, 5 )}.wav.vsnd", pos, 0.68f, Game.Random.Float( 0.94f, 1.06f ), 850f ) )
					ZMath.PlaySound3D( ZSounds.CrowbarSwing, pos, 0.6f, 0.78f );
				break;
			case 2: // Wood door kick impact
				if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/physics/wood/wood_crate_impact_hard{Game.Random.Int( 1, 4 )}.wav.vsnd", pos, 0.88f, Game.Random.Float( 0.92f, 1.08f ), 1400f ) )
					ZMath.PlaySound3D( ZSounds.MeleeConcrete, pos, 0.8f );
				break;
			case 3: // Metal door kick impact
				if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/physics/metal/metal_box_impact_hard{Game.Random.Int( 1, 3 )}.wav.vsnd", pos, 0.88f, Game.Random.Float( 0.92f, 1.08f ), 1400f ) )
					ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, 0.8f );
				break;
			case 4: // Flesh / body kick impact
				ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/weapons/melee/blunt_light{Game.Random.Int( 1, 8 )}.wav.vsnd", pos, 0.82f, Game.Random.Float( 0.94f, 1.06f ), 1100f );
				if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/physics/body/body_medium_impact_hard{Game.Random.Int( 1, 6 )}.wav.vsnd", pos, 0.82f, Game.Random.Float( 0.94f, 1.06f ), 1100f ) )
					ZMath.PlaySound3D( ZSounds.MeleeFlesh, pos, 0.85f );
				break;
			default: // World / prop kick impact
				ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/weapons/melee/blunt_light{Game.Random.Int( 1, 8 )}.wav.vsnd", pos, 0.72f, Game.Random.Float( 0.94f, 1.06f ), 1000f );
				if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/physics/concrete/concrete_impact_hard{Game.Random.Int( 1, 3 )}.wav.vsnd", pos, 0.68f, Game.Random.Float( 0.94f, 1.06f ), 1000f ) )
					ZMath.PlaySound3D( ZSounds.MeleeConcrete, pos, 0.7f );
				break;
		}
	}
	[Rpc.Broadcast]
	private void BroadcastLootSoundRpc( bool isZipper, Vector3 pos )
	{
		if ( Application.IsDedicatedServer ) return;
		ZMath.PlaySound3D( isZipper ? ZSounds.Zipper : ZSounds.GunFoley, pos, isZipper ? 0.7f : 0.6f );
	}
	[Rpc.Owner]
	private void OpenBombKeypadRpc( Guid bombId )
	{
		ActiveBombKeypad = Scene.Directory.FindByGuid( bombId )?.GetComponent<ZBombEntity>();
	}
	// ---- Host RPC Stubs (implementations live in ZPlayer.Host.cs) ----
	[Rpc.Host] public void RequestInfiltratorNeckSnapRpc() {
		Server_RequestInfiltratorNeckSnap();
	}
	[Rpc.Host] public void RequestInfiltratorDisguiseRpc() {
		Server_RequestInfiltratorDisguise();
	}
	[Rpc.Host] public void RequestAssassinDisarmRpc() {
		Server_RequestAssassinDisarm();
	}
	[Rpc.Host] public void RequestDoctorInspectRpc() {
		Server_RequestDoctorInspect();
	}
	[Rpc.Host] public void RequestEngineerCraftRpc( int kind ) {
		Server_RequestEngineerCraft( kind );
	}
	[Rpc.Host] public void RequestPlayPhraseRpc() {
		Server_RequestPlayPhrase();
	}
	[Rpc.Host] public void RequestDoGestureRpc( string gesture ) {
		Server_RequestDoGesture( gesture );
	}
	[Rpc.Host] private void ClientInputPacketRpc( int seq, Angles eye, float lean, float lookX, float lookY, Vector3 move, Vector3 vel, uint buttons, bool duck, bool onGround, bool swimming, bool climbing, float landFallSpeed, bool leanFoley, bool leanFoleyDir ) {
		Server_ApplyClientInputPacket( seq, eye, lean, lookX, lookY, move, vel, buttons, duck, onGround, swimming, climbing, landFallSpeed, leanFoley, leanFoleyDir );
	}
	[Rpc.Host] public void RequestChangePostureRpc( int posture ) {
		Server_RequestChangePosture( posture );
	}
	[Rpc.Host] public void RequestInspectRpc() {
		Server_RequestInspect();
	}
	[Rpc.Host] public void RequestToggleBipodRpc() {
		Server_RequestToggleBipod();
	}
	[Rpc.Host] public void RequestAdjustCarryDistRpc( float delta ) {
		Server_RequestAdjustCarryDist( delta );
	}
	[Rpc.Host] public void ApplySavedAppearanceRpc( string modelKey, string jacket, string pants, string boots, int facemap, int gloves, string hatAcc, string faceAcc, string bodyAcc, string rpName ) {
		Server_ApplySavedAppearance( modelKey, jacket, pants, boots, facemap, gloves, hatAcc, faceAcc, bodyAcc, rpName );
	}
	[Rpc.Host] public void ApplySavedColorRpc( float r, float g, float b ) {
		Server_ApplySavedColor( r, g, b );
	}
	[Rpc.Host] public void RequestEquipAttachmentRpc( string attId ) {
		Server_RequestEquipAttachment( attId );
	}
	[Rpc.Host] public void RequestToggleFakeRpc() {
		Server_RequestToggleFake();
	}
	[Rpc.Host] public void RequestDropRpc() {
		Server_RequestDrop();
	}
	[Rpc.Host] public void RequestUnloadRpc() {
		Server_RequestUnload();
	}
	[Rpc.Host] public void RequestToggleFlashlightRpc() {
		Server_RequestToggleFlashlight();
	}
	[Rpc.Host] public void RequestToggleNvgOrRadioRpc() {
		Server_RequestToggleNvgOrRadio();
	}
	[Rpc.Host] public void RequestCycleFireModeRpc() {
		Server_RequestCycleFireMode();
	}
	[Rpc.Host] public void RequestCheckMagRpc() {
		Server_RequestCheckMag();
	}
	[Rpc.Host] public void RequestReloadOrCycleRpc() {
		Server_RequestReloadOrCycle();
	}
	[Rpc.Host] public void RequestSelectSlotRpc( int slot ) {
		Server_RequestSelectSlot( slot );
	}
	[Rpc.Host] public void RequestSelectIndexRpc( int idx ) {
		Server_RequestSelectIndex( idx );
	}
	[Rpc.Host] public void RequestCycleSlotRpc( int dir ) {
		Server_RequestCycleSlot( dir );
	}
	[Rpc.Host] public void RequestDropArmorRpc( int slot ) {
		Server_RequestDropArmor( slot );
	}
	[Rpc.Host] public void RequestDropAmmoRpc( string ammoType, int count ) {
		Server_RequestDropAmmo( ammoType, count );
	}
	[Rpc.Host] public void RequestDropVirtualEquipRpc( string id ) {
		Server_RequestDropVirtualEquip( id );
	}
	[Rpc.Host] public void RequestFixDislocationRpc( int part ) {
		Server_RequestFixDislocation( part );
	}
	[Rpc.Host] public void RequestCheckSelfRpc() {
		Server_RequestCheckSelf();
	}
	[Rpc.Host] public void RequestDropItemIndexRpc( int index ) {
		Server_RequestDropItemIndex( index );
	}
	[Rpc.Host] public void RequestUnloadItemIndexRpc( int index ) {
		Server_RequestUnloadItemIndex( index );
	}
	[Rpc.Host] public void RequestToggleAttachmentRpc( int slot ) {
		Server_RequestToggleAttachment( slot );
	}
	[Rpc.Host] public void RequestKillSelfRpc() {
		Server_RequestKillSelf();
	}
	[Rpc.Host] public void RequestSuicideRpc() {
		Server_RequestSuicide();
	}
	[Rpc.Host] public void RequestSelfHealWithItemRpc( int itemIndex ) {
		Server_RequestSelfHealWithItem( itemIndex );
	}
	[Rpc.Host] public void RequestRollRevolverDrumRpc() {
		Server_RequestRollRevolverDrum();
	}
	[Rpc.Host] public void RequestSetRadioChannelRpc( int tenths ) {
		Server_RequestSetRadioChannel( tenths );
	}
	[Rpc.Host] public void RequestForgiveTkRpc() {
		Server_RequestForgiveTk();
	}
	[Rpc.Host] public void RequestLegKickRpc() {
		Server_RequestLegKick();
	}
	[Rpc.Host] public void RequestLootOnlyRpc() {
		Server_RequestLootOnly();
	}
	[Rpc.Host] public void RequestUseInteractRpc( bool holdingRmb ) {
		Server_RequestUseInteract( holdingRmb );
	}
	[Rpc.Host] public void RequestTakeLootItemRpc( Guid targetId, int index ) {
		Server_RequestTakeLootItem( targetId, index );
	}
}

public sealed class ZPoisonedProp : Component
{
	public bool IsVxPoisoned { get; set; }
}
