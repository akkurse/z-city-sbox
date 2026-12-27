namespace ZCity;

/// <summary>
/// Two-phase ValveBiped skeletal animator &amp; TPIK solver:
/// - Primary path: native GMod m_anm.mdl / f_anm.mdl .zanim playback (3x3 directional walk/run/cwalk,
///   3x3 STUDIO_DELTA aimlayer_*, Source 1 m_flGoalFeetYaw lower-body turn lag, kick_anim_m/f &amp; gestures).
/// - Fallback path: citizen_human_male Driver retarget for non-ValveBiped models (e.g. Slugcat) or missing .zanim.
/// - Layered ManipulateBoneAngles engine (sh_bonemethods.lua) in parent bone space.
/// - Exact analytical 2-bone arm IK (Law of Cosines in ValveBiped hinge plane, zero elbow twist/gimbal lock),
///   always-on procedural Ulna/Wrist/Elbow helper bones, and hand-local weapon/ZFingerPoses finger posing.
/// - 1P head-hide with full-size 1P shadow proxy &amp; bonemerged headgear shadows, plus SmoothUnfake 0.8s SLERP.
/// </summary>
public sealed class ZValveBipedRetarget : Component
{
	public SkinnedModelRenderer Driver { get; set; }
	public SkinnedModelRenderer Target { get; set; }
	public SkinnedModelRenderer BoneMergeBandage { get; set; }
	public SkinnedModelRenderer BoneMergeTeamBand { get; set; }
	public SkinnedModelRenderer OldRagdollRenderer { get; set; }
	public float UnfakeStartTime { get; set; }

	public bool IsFemale { get; set; }
	public bool IsFirstPerson { get; set; }
	public bool IsLocalViewer { get; set; }
	public bool HideAll { get; set; }
	public float LeanAmount { get; set; }
	public bool IsTwoHandedFirearm { get; set; }
	public bool IsFirearm { get; set; }
	public bool IsReloading { get; set; }
	public bool IsCrouching { get; set; }
	public bool IsMoving { get; set; }
	public bool IsOnGround { get; set; } = true;
	public bool IsSwimming { get; set; }
	public bool IsSprinting { get; set; }
	public bool IsOnFire { get; set; }
	public bool IsAiming { get; set; }
	public bool IsZombie { get; set; }
	public float DuckFraction { get; set; } = -1f;
	public bool GoProMode { get; set; }
	public bool Handcuffed { get; set; }
	public Vector3 Velocity { get; set; }
	public string HoldType { get; set; } = "normal";
	public float PlaybackRateMul { get; set; } = 1f;
	public float LookAwayX { get; set; }
	public float LookAwayY { get; set; }
	public Angles EyeAngles { get; set; }
	public Angles AllViewPunch { get; set; }
	public Vector3 DesiredWeaponPos { get; set; }
	public float BreathScale { get; set; } = 1f;
	public float LArmFracture { get; set; }
	public bool AmpHead { get; set; }
	public bool AmpLArm { get; set; }
	public bool AmpRArm { get; set; }
	public bool AmpLLeg { get; set; }
	public bool AmpRLeg { get; set; }

	// One-shot kick / gesture overlays
	public float KickStartTime { get; set; } = -10f;
	public string KickSeqName { get; set; } = "kick_pistol";
	public float KickSpeedMul { get; set; } = 1f;
	public float GestureStartTime { get; set; } = -10f;
	public string GestureSeqName { get; set; } = "";

	// TPIK arm targets (set each frame by ZWeaponController when holding an item)
	public bool RightIkEnabled { get; set; }
	public Transform RightHandWorld { get; set; }
	public bool LeftIkEnabled { get; set; }
	public Transform LeftHandWorld { get; set; }
	public SkinnedModelRenderer WeaponFingerSource { get; set; }
	public Transform[] WeaponLiveWorldBones { get; set; }
	public string HoldPoseL { get; set; } = "";
	public string HoldPoseR { get; set; } = "";
	public bool CurlGripR { get; set; }
	public bool CurlGripL { get; set; }
	public bool IsFiring { get; set; }
	public bool StupidGun { get; set; }
	public bool IsExactFake { get; set; }

	public bool HasActiveTarget => Target.IsValid() && Target.Model is not null && !Target.Model.IsError && Target.Model.BoneCount > 0;
	public bool UsingNativeAnm => _useNativeAnm;
	public float GoalFeetYaw => _goalFeetYaw;
	public bool HasFpShadowProxy => _fpShadowGo.IsValid() && _fpShadowGo.Enabled;
	public Vector3 EffectiveVelocity
	{
		get
		{
			if ( IsLocalViewer ) return Velocity;
			if ( _hasPrevRootPos && _proxyStillTime >= 0.20f ) return Vector3.Zero;
			if ( Velocity.LengthSquared > 1f ) return Velocity;
			return _hasPrevRootPos ? _proxyVelSmooth : Velocity;
		}
	}

	/// <summary>Exact Z-City hg.IdealMassPlayer (lua/homigrad/sh_utility.lua:930-947) per-bone ragdoll masses.</summary>
	public static readonly Dictionary<string, float> IdealMassPlayer = new( StringComparer.OrdinalIgnoreCase )
	{
		["ValveBiped.Bip01_Pelvis"]     = 12.775918f,
		["ValveBiped.Bip01_Spine2"]     = 24.363365f,
		["ValveBiped.Bip01_Spine1"]     = 24.363365f,
		["ValveBiped.Bip01_R_UpperArm"] = 3.494137f,
		["ValveBiped.Bip01_L_UpperArm"] = 3.441034f,
		["ValveBiped.Bip01_L_Forearm"]  = 1.765573f,
		["ValveBiped.Bip01_L_Hand"]     = 1.077989f,
		["ValveBiped.Bip01_R_Forearm"]  = 1.756743f,
		["ValveBiped.Bip01_R_Hand"]     = 1.021432f,
		["ValveBiped.Bip01_R_Thigh"]    = 10.212161f,
		["ValveBiped.Bip01_R_Calf"]     = 4.958090f,
		["ValveBiped.Bip01_Head1"]      = 5.169750f,
		["ValveBiped.Bip01_L_Thigh"]    = 10.213202f,
		["ValveBiped.Bip01_L_Calf"]     = 4.980968f,
		["ValveBiped.Bip01_L_Foot"]     = 2.384816f,
		["ValveBiped.Bip01_R_Foot"]     = 2.384816f,
	};

	private static readonly Dictionary<string, float> IdealMassPlayerSanitized = BuildIdealMassSanitized();

	private static Dictionary<string, float> BuildIdealMassSanitized()
	{
		var d = new Dictionary<string, float>( IdealMassPlayer.Count * 2, StringComparer.OrdinalIgnoreCase );
		foreach ( var kv in IdealMassPlayer )
		{
			d[kv.Key] = kv.Value;
			string san = ZBoneUtil.Sanitize( kv.Key );
			if ( !ReferenceEquals( san, kv.Key ) ) d[san] = kv.Value;
		}
		return d;
	}

	public static bool TryGetIdealMass( string boneName, out float mass )
	{
		if ( string.IsNullOrEmpty( boneName ) ) { mass = 0f; return false; }
		if ( IdealMassPlayerSanitized.TryGetValue( boneName, out mass ) ) return true;
		string san = ZBoneUtil.Sanitize( boneName );
		return !ReferenceEquals( san, boneName ) && IdealMassPlayerSanitized.TryGetValue( san, out mass );
	}

	public static void ApplyValveIdealMasses( ModelPhysics mp )
	{
		if ( !mp.IsValid() || mp.Model is null ) return;
		var byIdx = new Dictionary<int, string>();
		foreach ( var b in mp.Model.Bones.AllBones ) byIdx[b.Index] = b.Name ?? "";
		foreach ( var part in mp.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			if ( byIdx.TryGetValue( part.Bone, out var name ) && TryGetIdealMass( name, out float mass ) )
				part.Component.MassOverride = mass;
		}
	}

	private struct BonePair
	{
		public int HumanIdx;
		public int ValveIdx;
		public Rotation DeltaRot;
	}

	private static readonly (string H, string V)[] CorePairs =
	[
		("pelvis",      "ValveBiped.Bip01_Pelvis"),
		("spine_0",     "ValveBiped.Bip01_Spine"),
		("spine_1",     "ValveBiped.Bip01_Spine1"),
		("spine_2",     "ValveBiped.Bip01_Spine2"),
		("spine_2",     "ValveBiped.Bip01_Spine4"),
		("neck_0",      "ValveBiped.Bip01_Neck1"),
		("head",        "ValveBiped.Bip01_Head1"),
		("clavicle_L",  "ValveBiped.Bip01_L_Clavicle"),
		("arm_upper_L", "ValveBiped.Bip01_L_UpperArm"),
		("arm_lower_L", "ValveBiped.Bip01_L_Forearm"),
		("hand_L",      "ValveBiped.Bip01_L_Hand"),
		("clavicle_R",  "ValveBiped.Bip01_R_Clavicle"),
		("arm_upper_R", "ValveBiped.Bip01_R_UpperArm"),
		("arm_lower_R", "ValveBiped.Bip01_R_Forearm"),
		("hand_R",      "ValveBiped.Bip01_R_Hand"),
		("leg_upper_L", "ValveBiped.Bip01_L_Thigh"),
		("leg_lower_L", "ValveBiped.Bip01_L_Calf"),
		("ankle_L",     "ValveBiped.Bip01_L_Foot"),
		("leg_upper_R", "ValveBiped.Bip01_R_Thigh"),
		("leg_lower_R", "ValveBiped.Bip01_R_Calf"),
		("ankle_R",     "ValveBiped.Bip01_R_Foot"),
	];

	private static readonly Dictionary<string, string> BoneAliases = new( StringComparer.OrdinalIgnoreCase )
	{
		["head"] = "ValveBiped.Bip01_Head1",
		["neck"] = "ValveBiped.Bip01_Neck1",
		["spine"] = "ValveBiped.Bip01_Spine",
		["spine1"] = "ValveBiped.Bip01_Spine1",
		["spine2"] = "ValveBiped.Bip01_Spine2",
		["spine4"] = "ValveBiped.Bip01_Spine4",
		["pelvis"] = "ValveBiped.Bip01_Pelvis",
		["r_upperarm"] = "ValveBiped.Bip01_R_UpperArm",
		["r_forearm"] = "ValveBiped.Bip01_R_Forearm",
		["l_upperarm"] = "ValveBiped.Bip01_L_UpperArm",
		["l_forearm"] = "ValveBiped.Bip01_L_Forearm",
		["l_clavicle"] = "ValveBiped.Bip01_L_Clavicle",
		["r_clavicle"] = "ValveBiped.Bip01_R_Clavicle",
	};

	public static string NormalizeTpikBoneName( string raw )
	{
		if ( string.IsNullOrEmpty( raw ) ) return "";
		if ( raw.StartsWith( "ValveBiped.Bip01_", StringComparison.OrdinalIgnoreCase ) ) return raw;
		if ( raw.StartsWith( "ValveBiped_Bip01_", StringComparison.OrdinalIgnoreCase ) )
			return "ValveBiped.Bip01_" + raw[17..];
		string s = raw;
		if ( s.StartsWith( "Bip01 ", StringComparison.OrdinalIgnoreCase ) || s.StartsWith( "Bip01_", StringComparison.OrdinalIgnoreCase ) )
			s = s[6..];
		if ( s.Length > 2 && (s[0] is 'R' or 'r' or 'L' or 'l') && (s[1] is ' ' or '_') )
			return "ValveBiped.Bip01_" + char.ToUpperInvariant( s[0] ) + "_" + s[2..];
		return raw;
	}

	// Native m_anm / f_anm animation state
	private ZAnimBank _anmBank;
	private ZAnimBank _kickBank;
	private bool _anmBankIsFemale;
	private bool _useNativeAnm;
	private int[] _valveToAnm = [];
	private int[] _anmToValve = [];
	private int[] _kickToAnm = [];
	private bool[] _anmIsUpperBody = [];
	private bool[] _anmIsArmOrFinger = [];
	private bool _useAnmRotDelta;
	private Rotation[] _anmBoneDelta = [];
	private Rotation[] _anmParentDeltaInv = [];
	private Vector3[] _anmPos = [], _anmPrevPos = [], _anmIdleP = [], _anmWalkP = [], _anmRunP = [], _anmCrouchP = [], _anmJumpP = [];
	private Rotation[] _anmRot = [], _anmPrevRot = [], _anmIdleR = [], _anmWalkR = [], _anmRunR = [], _anmCrouchR = [], _anmJumpR = [];
	private Vector3[] _tmpP0 = [], _tmpP1 = [], _tmpP2 = [], _tmpKickP = [];
	private Rotation[] _tmpR0 = [], _tmpR1 = [], _tmpR2 = [], _tmpKickR = [];
	private float _goalFeetYaw;
	private bool _hasGoalFeetYaw;
	private float _moveU, _moveV, _moveBlend, _runBlend, _crouchBlend, _airBlend, _swimBlend, _swimMoveBlend;
	private float _locoCycle, _idleCycle, _airCycle, _swimCycle, _reloadOverlayCycle;
	private float _locoRate = 1f;
	private string _lastHoldType = "";
	private bool _lastFastSprint;
	private float _htBlendStart = -10f;
	private bool _hasPrevAnmPose;
	private float _anmPelvisRatio = 1f;
	private float _smoothLean;
	private bool _suppressLeftIkForGesture;
	private bool _canShrinkHead;
	private bool _wasHidden;
	private bool _switchBlendActive;
	private float _switchBlendStart;
	private float _switchBlendDur = 0.26f;
	private bool _hasLastSolvedHands;
	private Transform _lastSolvedR = global::Transform.Zero;
	private Transform _lastSolvedL = global::Transform.Zero;
	private bool _hasSwitchStartR;
	private bool _hasSwitchStartL;
	private Transform _switchStartR = global::Transform.Zero;
	private Transform _switchStartL = global::Transform.Zero;
	private Rotation[] _switchStartFingerLocal = [];
	private Transform[] _switchCurFingerLocal = [];
	private GameObject _fpShadowGo;
	private SkinnedModelRenderer _fpShadowSmr;
	private Transform _lastRootTx = global::Transform.Zero;
	private bool _hasEyesLocal;
	private Transform _headToEyesLocal;
	private bool _applyUnarmedLook;
	private float _unarmedYawDeg;
	private float _unarmedPitchDeg;

	public void NotifyWeaponSwitch( float duration = 0.26f )
	{
		if ( _worldPose.Length == 0 || !Target.IsValid() ) return;
		_switchBlendStart = Time.Now;
		_switchBlendDur = Math.Clamp( duration, 0.10f, 0.60f );
		_switchBlendActive = true;
		_hasSwitchStartR = _hasLastSolvedHands && IsValidTx( _lastSolvedR );
		_hasSwitchStartL = _hasLastSolvedHands && IsValidTx( _lastSolvedL );
		if ( _hasSwitchStartR ) _switchStartR = _lastSolvedR;
		if ( _hasSwitchStartL ) _switchStartL = _lastSolvedL;

		if ( _switchStartFingerLocal.Length != _worldPose.Length )
			_switchStartFingerLocal = new Rotation[_worldPose.Length];
		for ( int i = 0; i < _worldPose.Length; i++ )
		{
			if ( i >= _isFingerBone.Length || _isFingerBone[i] == 0 ) continue;
			int p = _parentIdx[i];
			if ( p < 0 || p >= _worldPose.Length ) continue;
			var pRot = _worldPose[p].Rotation;
			var cRot = _worldPose[i].Rotation;
			if ( IsValidRot( pRot ) && IsValidRot( cRot ) )
				_switchStartFingerLocal[i] = (pRot.Inverse * cRot).Normal;
			else
				_switchStartFingerLocal[i] = Rotation.Identity;
		}
	}

	// Layered ManipulateBoneAngles engine (sh_bonemethods.lua) — int bone-index keyed + flat sum arrays (zero per-frame string/dict churn)
	private struct BoneLayer
	{
		public Vector3 Pos;
		public Angles Ang;
		public int FrameSet;
	}
	private readonly Dictionary<int, Dictionary<string, BoneLayer>> _layers = new();
	private Vector3[] _layerSumPos = [];
	private Angles[] _layerSumAng = [];
	private bool[] _hasLayerSum = [];
	private bool _hasAnyLayerTotal;
	private readonly List<string> _tmpDeadLayers = new();
	private readonly List<int> _tmpDeadLayerBones = new();
	private List<(string Key, BoneLayer Val)> _tmpUpdatedLayers = new();
	private int _layerFrame;
	private bool _layersDirtyAfterBase;

	// IK blend & wall-avoidance state (cl_tpik.lua)
	private float _lerpLh, _lerpRh;
	private Transform _lastTargetR = global::Transform.Zero;
	private Transform _lastTargetL = global::Transform.Zero;
	private bool _hasLastTargetR, _hasLastTargetL;
	private float _elbowWallHitR, _elbowWallHitL;
	private Vector3 _elbowWallNormR = Vector3.Right;
	private Vector3 _elbowWallNormL = Vector3.Left;
	private Vector3 _lastFractureLh;
	private Rotation _lastFractureLhRot = Rotation.Identity;
	private bool _hasFractureLh;
	private float _cuffedCrouchLerp;
	private float _pistol1pBlend;
	private float _smoothLookX, _smoothLookY;
	private float _triggerAngle;
	private float _recoilAnimTime = -10f;
	private float _recoilAnimForce;
	private int _recoilAnimBullets = 1;
	private float _hitFlinchTime = -10f;
	private float _hitFlinchDur = 0.34f;
	private float _hitFlinchStrength = 1f;
	private float _hitFlinchYaw;
	private float _hitFlinchPitchSign = -1f;
	private string _hitFlinchZone = "chest";
	private float _gestureHitstopUntil = -10f;
	private float _gestureHitstopAccum;
	private float _procReloadCycle;
	private bool _hadNativeReloadSeq;
	private Vector3 _prevRootPos;
	private Vector3 _proxyVelSmooth;
	private float _proxyStillTime;
	private bool _hasPrevRootPos;
	private Transform[] _bmWorldTmp = [];
	private bool[] _bmPlacedTmp = [];
	private readonly List<SkinnedModelRenderer> _cachedBmChildren = new();
	private int _cachedBmChildCount = -1;
	private float _nextBmRefreshTime = -10f;
	private int _driverClothingChildCount = -1;
	private SkinnedModelRenderer _cachedUnfakeRagdoll;
	private GameObject[] _unfakeRagdollBones = [];
	private string _gestureLower = "";
	private bool _basePoseReady;

	private Model _cachedHuman, _cachedTarget;
	private BonePair[] _boneMap = [];
	private int[] _valveToPairIdx = [];
	private int[] _parentIdx = [];
	private int[] _topoOrder = [];
	private Transform[] _bindLocal = [];
	private Transform[] _bindModelSpace = [];
	private Transform[] _worldPose = [];
	private Transform[] _preUnfakePose = [];
	private Transform[] _fpHeadUncollapsedWorld = [];
	private bool[] _hasFpHeadUncollapsed = [];
	private Transform[] _fingerCurWorld = [];
	private Transform[] _fingerTgtWorld = [];
	private bool[] _fingerHasTgt = [];
	private Rotation[] _layerWorldRot = [];
	private bool[] _isShrunk = [];
	private bool[] _isAmpShrunk = [];
	private bool[] _isFpHeadHidden = [];
	private bool[] _unfakeFound = [];
	private string[] _boneNames = [];
	private int[] _isFingerBone = []; // 0=no, 1=L_F1..4 base, 2=R_F1..4 base, 3=R_Finger12, 4=L_F0, 5=R_F0, 6=L_F01, 7=R_F01, 8=L_F02, 9=R_F02, 10=L_F*1/*2, 11=R_F*1/*2
	private int _pelvisV = -1, _pelvisH = -1;
	private int _spineV = -1, _spine1V = -1, _spine2V = -1, _spine4V = -1, _neckV = -1, _headV = -1;
	private int _lUpperV = -1, _lForeV = -1, _lHandV = -1, _lUlnaV = -1, _lWristV = -1, _lElbowV = -1;
	private int _rUpperV = -1, _rForeV = -1, _rHandV = -1, _rUlnaV = -1, _rWristV = -1, _rElbowV = -1;
	private int _lCalfV = -1, _rCalfV = -1, _rFinger12V = -1;
	private float _lUpperLen = 11.7f, _lForeLen = 11.5f, _rUpperLen = 11.7f, _rForeLen = 11.5f;
	private Rotation _bindHandToForeL = Rotation.Identity, _bindHandToForeR = Rotation.Identity;
	private Rotation _bindUpperToForeL = Rotation.Identity, _bindUpperToForeR = Rotation.Identity;
	private Transform _bindForeToUlnaL = global::Transform.Zero, _bindForeToWristL = global::Transform.Zero;
	private Transform _bindForeToUlnaR = global::Transform.Zero, _bindForeToWristR = global::Transform.Zero;
	private Transform _bindUpperToElbowL = global::Transform.Zero, _bindUpperToElbowR = global::Transform.Zero;
	private float _pelvisHeightRatio = 1f;
	private readonly Dictionary<string, int> _nameToIdx = new( StringComparer.OrdinalIgnoreCase );

	private Model _cachedWepModel;
	private int[] _valveToWepBone = [];
	private int _wepLHandIdx = -1, _wepRHandIdx = -1;
	private ZAnimBank _fingerBank;
	private Vector3[] _fingerBankPos;
	private Rotation[] _fingerBankRot;
	private ZAnimBank _leftFingerBank;
	private Vector3[] _leftFingerBankPos;
	private Rotation[] _leftFingerBankRot;
	private ZAnimBank _cachedFingerBank;
	private int[] _valveToBankBone = [];
	private int _bankLHandIdx = -1, _bankRHandIdx = -1;
	private ZAnimBank _cachedLeftFingerBank;
	private int[] _valveToLeftBankBone = [];
	private int _leftBankLHandIdx = -1;

	private sealed class BoneMergeLayout
	{
		public int[] Topo;
		public int[] Parent;
		public string[] Names;
		public Transform[] BindLocal;
	}

	private static int _cacheVersion;
	private const int ExpectedCacheVersion = 3;
	private int _instanceLayoutVersion;
	private const int ExpectedInstanceLayoutVersion = 7;
	private static readonly Dictionary<Model, Transform[]> BindModelSpaceCache = new();
	private static readonly Dictionary<Model, BoneMergeLayout> BoneMergeLayoutCache = new();
	public static void ClearBindCache() { BindModelSpaceCache.Clear(); BoneMergeLayoutCache.Clear(); }

	/// <summary>Exact Source 1 mstudioseqdesc_t paramstart/paramend (aim_yaw, aim_pitch) from garrysmod_dir.vpk models/m_anm.mdl.</summary>
	private static readonly Dictionary<string, (float Ys, float Ye, float Ps, float Pe)> AimBoundsMale = new( StringComparer.OrdinalIgnoreCase )
	{
		["aimlayer_ar2"]             = (-47.25f, +52.48f, -53.51f, +47.52f),
		["aimlayer_camera"]          = (-46.55f, +41.07f, -51.34f, +42.01f),
		["aimlayer_camera_crouch"]   = (-52.51f, +33.81f, -44.13f, +39.96f),
		["aimlayer_crossbow"]        = (-47.59f, +51.80f, -52.92f, +47.84f),
		["aimlayer_dual"]            = (-47.73f, +49.88f, -68.10f, +64.45f),
		["aimlayer_dual_crouch"]     = (-47.17f, +49.68f, -67.03f, +64.17f),
		["aimlayer_knife"]           = (+68.23f, -57.95f, -84.48f, +47.71f),
		["aimlayer_knife_crouch"]    = (+67.83f, -56.79f, -84.49f, +48.26f),
		["aimlayer_magic"]           = (-63.40f, +71.29f, -67.54f, +75.22f),
		["aimlayer_magic_crouch"]    = (-63.35f, +71.29f, -67.09f, +75.34f),
		["aimlayer_melee"]           = (-48.57f, +48.59f, -30.37f, +49.98f),
		["aimlayer_melee2"]          = (+49.28f, -49.33f, -52.50f, +59.32f),
		["aimlayer_melee2_crouch"]   = (+49.35f, -49.27f, -52.58f, +59.30f),
		["aimlayer_physgun"]         = (+57.72f, -47.83f, -45.99f, +38.07f),
		["aimlayer_physgun_crouch"]  = (+52.52f, -49.44f, -53.85f, +41.77f),
		["aimlayer_pistol"]          = (-47.99f, +50.71f, -61.75f, +60.06f),
		["aimlayer_pistol_crouch"]   = (+33.59f, -37.10f, -47.40f, +34.59f),
		["aimlayer_revolver"]        = (+54.04f, -53.69f, -58.75f, +81.74f),
		["aimlayer_rpg"]             = (-48.57f, +48.59f, -44.99f, +49.98f),
		["aimlayer_rpg_crouch"]      = (+32.44f, -41.13f, -36.00f, +42.29f),
		["aimlayer_shotgun"]         = (-47.59f, +51.80f, -52.92f, +47.84f),
		["aimlayer_slam"]            = (-60.71f, +39.23f, -53.81f, +53.02f),
		["aimlayer_slam_crouch"]     = (-50.06f, +36.70f, -54.46f, +60.87f),
		["aimlayer_smg"]             = (-47.25f, +52.48f, -53.51f, +47.52f),
	};

	/// <summary>Exact Source 1 mstudioseqdesc_t paramstart/paramend (aim_yaw, aim_pitch) from garrysmod_dir.vpk models/f_anm.mdl.</summary>
	private static readonly Dictionary<string, (float Ys, float Ye, float Ps, float Pe)> AimBoundsFemale = new( StringComparer.OrdinalIgnoreCase )
	{
		["aimlayer_ar2"]             = (-48.14f, +51.54f, -53.07f, +47.25f),
		["aimlayer_camera"]          = (-46.44f, +41.09f, -51.74f, +40.11f),
		["aimlayer_camera_crouch"]   = (-52.32f, +33.46f, -44.47f, +37.62f),
		["aimlayer_crossbow"]        = (-46.59f, +52.77f, -52.16f, +48.23f),
		["aimlayer_dual"]            = (-47.73f, +49.87f, -68.85f, +64.55f),
		["aimlayer_dual_crouch"]     = (-47.17f, +49.60f, -67.93f, +64.36f),
		["aimlayer_knife"]           = (+67.44f, -57.98f, -86.11f, +47.56f),
		["aimlayer_knife_crouch"]    = (+67.17f, -56.17f, -86.76f, +49.73f),
		["aimlayer_magic"]           = (-63.41f, +71.21f, -69.74f, +74.77f),
		["aimlayer_magic_crouch"]    = (-63.11f, +70.99f, -69.27f, +75.80f),
		["aimlayer_melee"]           = (-49.95f, +48.48f, -30.44f, +50.19f),
		["aimlayer_melee2"]          = (+49.28f, -49.33f, -51.15f, +57.98f),
		["aimlayer_melee2_crouch"]   = (+49.35f, -49.27f, -51.24f, +57.97f),
		["aimlayer_physgun"]         = (+55.60f, -48.38f, -45.68f, +38.15f),
		["aimlayer_physgun_crouch"]  = (+56.83f, -50.86f, -54.12f, +42.64f),
		["aimlayer_pistol"]          = (-46.98f, +50.02f, -65.12f, +60.08f),
		["aimlayer_pistol_crouch"]   = (+34.54f, -37.15f, -41.08f, +34.85f),
		["aimlayer_revolver"]        = (+53.17f, -54.41f, -61.62f, +82.84f),
		["aimlayer_rpg"]             = (-49.95f, +48.48f, -44.87f, +50.19f),
		["aimlayer_rpg_crouch"]      = (+32.66f, -42.39f, -35.68f, +41.07f),
		["aimlayer_shotgun"]         = (-46.59f, +52.77f, -52.16f, +48.23f),
		["aimlayer_slam"]            = (-60.42f, +39.61f, -54.91f, +53.04f),
		["aimlayer_slam_crouch"]     = (-49.06f, +37.88f, -56.31f, +59.74f),
		["aimlayer_smg"]             = (-48.14f, +51.54f, -53.07f, +47.25f),
	};

	/// <summary>Exact sh_utility.lua:982-989 TauntLeftHand gestures + m_anm/f_anm item gestures that release left-hand TPIK while active.</summary>
	private static readonly HashSet<string> TauntLeftHandGestures = new( StringComparer.OrdinalIgnoreCase )
	{
		"gesture_agree",
		"gesture_signal_halt",
		"gesture_becon",
		"gesture_disagree",
		"gesture_salute",
		"gesture_wave",
		"gesture_signal_forward",
		"gesture_item_drop",
		"gesture_item_give",
		"gesture_item_place",
		"gesture_item_throw",
	};

	/// <summary>
	/// Supply animated finger bones from a ZAnimBank + evaluated model-space bone arrays when no separate weapon SkinnedModelRenderer exists
	/// (e.g. weapon_hands_sh fists/claws from c_arms_animations.zanim / furry_fists.zanim / v_me_fists.zanim).
	/// Auto-cleared at the end of FinalizeIkAndPush().
	/// </summary>
	public void SetFingerBankPose( ZAnimBank bank, Vector3[] modelPos, Rotation[] modelRot )
	{
		_fingerBank = bank;
		_fingerBankPos = modelPos;
		_fingerBankRot = modelRot;
	}

	/// <summary>
	/// Supply left-hand-only animated finger bones (e.g. ZManip door/interact overlay) without disturbing right-hand
	/// WeaponFingerSource or right-hand fists _fingerBank. Auto-cleared at the end of FinalizeIkAndPush().
	/// </summary>
	public void SetLeftFingerBankPose( ZAnimBank bank, Vector3[] modelPos, Rotation[] modelRot )
	{
		_leftFingerBank = bank;
		_leftFingerBankPos = modelPos;
		_leftFingerBankRot = modelRot;
	}

	public void InvalidateCache()
	{
		_instanceLayoutVersion = 0;
		_cachedHuman = null;
		_cachedTarget = null;
		_cachedWepModel = null;
		_cachedFingerBank = null;
		_cachedLeftFingerBank = null;
		_fingerBank = null;
		_fingerBankPos = null;
		_fingerBankRot = null;
		_leftFingerBank = null;
		_leftFingerBankPos = null;
		_leftFingerBankRot = null;
		_anmBank = null;
		_kickBank = null;
		_boneMap = [];
		_valveToWepBone = [];
		_valveToBankBone = [];
		_valveToLeftBankBone = [];
		_worldPose = [];
		_topoOrder = [];
		_anmIsUpperBody = [];
		_anmIsArmOrFinger = [];
		_anmBoneDelta = [];
		_anmParentDeltaInv = [];
		_useAnmRotDelta = false;
		_nameToIdx.Clear();
		_headV = -1;
		_canShrinkHead = false;
		_useNativeAnm = false;
		_hasPrevAnmPose = false;
		_hasGoalFeetYaw = false;
		_basePoseReady = false;
		_hasLastTargetR = false;
		_hasLastTargetL = false;
		_hasFractureLh = false;
		_suppressLeftIkForGesture = false;
		_smoothLean = 0f;
		_lerpRh = 0f;
		_lerpLh = 0f;
		_elbowWallHitR = 0f;
		_elbowWallHitL = 0f;
		_hitFlinchTime = -10f;
		_gestureHitstopUntil = -10f;
		_gestureHitstopAccum = 0f;
		_gestureLower = "";
		_locoRate = 1f;
		_lastFastSprint = false;
		_reloadOverlayCycle = 0f;
		_procReloadCycle = 0f;
		_hadNativeReloadSeq = false;
		_triggerAngle = 0f;
		_hasPrevRootPos = false;
		_proxyVelSmooth = Vector3.Zero;
		_proxyStillTime = 0f;
		_cachedBmChildren.Clear();
		_cachedBmChildCount = -1;
		_nextBmRefreshTime = -10f;
		_driverClothingChildCount = -1;
		_cachedUnfakeRagdoll = null;
		_unfakeRagdollBones = [];
		ResetBoneLayers();
		if ( _fpShadowGo.IsValid() ) _fpShadowGo.Enabled = false;
	}

	public void TriggerShootFlinch( float force, int numBullets )
	{
		_recoilAnimTime = Time.Now;
		_recoilAnimForce = force;
		_recoilAnimBullets = Math.Max( 1, numBullets );
	}

	/// <summary>Triggers a directional 3P upper-body hit-flinch reaction away from incoming world impact direction.</summary>
	public void TriggerHitFlinch( Vector3 hitDirWorld, ZHitGroup hitGroup, float intensity = 1f )
	{
		string zone = hitGroup switch
		{
			ZHitGroup.Head => "head",
			ZHitGroup.Neck => "neck",
			ZHitGroup.Stomach or ZHitGroup.Pelvis => "stomach",
			ZHitGroup.LeftArm => "left",
			ZHitGroup.RightArm => "right",
			_ => "chest"
		};
		float yawLocal = 0f;
		float pitchSign = -1f;
		if ( hitDirWorld.LengthSquared > 1e-4f )
		{
			var d = hitDirWorld.Normal;
			var bodyRot = Target.IsValid() ? Target.WorldRotation : WorldRotation;
			float fwdDot = Vector3.Dot( bodyRot.Forward, d );
			float rightDot = Vector3.Dot( bodyRot.Right, d );
			yawLocal = Math.Clamp( rightDot * 1.15f, -1f, 1f );
			pitchSign = fwdDot > 0.25f ? 1f : -1f;
		}
		TriggerHitFlinch( intensity, zone, yawLocal );
		_hitFlinchPitchSign = pitchSign;
	}

	/// <summary>Triggers a visceral 3P upper-body hit-flinch reaction on melee/fist/bullet impact.</summary>
	public void TriggerHitFlinch( float strength = 1f, string hitZone = "chest", float hitYawLocal = 0f )
	{
		_hitFlinchTime = Time.Now;
		_hitFlinchStrength = Math.Clamp( strength, 0.25f, 2.2f );
		_hitFlinchDur = Math.Clamp( 0.28f + _hitFlinchStrength * 0.08f, 0.28f, 0.46f );
		_hitFlinchZone = string.IsNullOrEmpty( hitZone ) ? "chest" : hitZone.ToLowerInvariant();
		_hitFlinchYaw = Math.Clamp( hitYawLocal, -1f, 1f );
		_hitFlinchPitchSign = -1f;
	}

	/// <summary>Briefly freezes the active 3P melee/fist attack gesture at impact for visceral hitstop weight.</summary>
	public void TriggerAttackHitstop( float duration = 0.08f )
	{
		float d = Math.Clamp( duration, 0.02f, 0.16f );
		_gestureHitstopUntil = MathF.Max( _gestureHitstopUntil, Time.Now + d );
	}

	public void TriggerKick( string seqName = "kick_pistol", float speedMul = 1f )
	{
		string norm = string.IsNullOrEmpty( seqName ) ? "kick_pistol" : seqName.Replace( "_base", "", StringComparison.OrdinalIgnoreCase );
		KickSeqName = string.IsNullOrEmpty( norm ) ? "kick_pistol" : norm;
		KickSpeedMul = Math.Clamp( speedMul, 0.5f, 3f );
		KickStartTime = Time.Now;
	}

	public void TriggerGesture( string seqName )
	{
		if ( string.IsNullOrEmpty( seqName ) ) return;
		if ( seqName.StartsWith( "flinch", StringComparison.OrdinalIgnoreCase ) )
		{
			string lower = seqName.ToLowerInvariant();
			string zone = lower.Contains( "head" ) ? "head"
				: lower.Contains( "stomach" ) || lower.Contains( "gut" ) ? "stomach"
				: lower.Contains( "left" ) || lower.Contains( "larm" ) ? "left"
				: lower.Contains( "right" ) || lower.Contains( "rarm" ) ? "right"
				: "chest";
			float str = lower.Contains( "heavy" ) ? 1.5f : (lower.Contains( "light" ) ? 0.7f : 1.1f);
			TriggerHitFlinch( str, zone, zone == "left" ? -0.8f : (zone == "right" ? 0.8f : 0f) );
			return;
		}
		if ( seqName.Equals( "surrender", StringComparison.OrdinalIgnoreCase ) || seqName.Equals( "cower", StringComparison.OrdinalIgnoreCase ) )
			seqName = "idle_all_cower";
		GestureSeqName = seqName;
		_gestureLower = seqName.ToLowerInvariant();
		GestureStartTime = Time.Now;
		_gestureHitstopUntil = -10f;
		_gestureHitstopAccum = 0f;
	}

	private int ResolveLayerBoneIdx( string aliasOrName )
	{
		if ( string.IsNullOrEmpty( aliasOrName ) ) return -1;
		int fast = aliasOrName switch
		{
			"head" => _headV,
			"neck" => _neckV,
			"spine" => _spineV,
			"spine1" => _spine1V,
			"spine2" => _spine2V,
			"spine4" => _spine4V,
			"pelvis" => _pelvisV,
			"r_upperarm" => _rUpperV,
			"r_forearm" => _rForeV,
			"l_upperarm" => _lUpperV,
			"l_forearm" => _lForeV,
			_ => -2
		};
		if ( fast != -2 ) return fast;
		string boneName = BoneAliases.TryGetValue( aliasOrName, out var mapped ) ? mapped : aliasOrName;
		return _nameToIdx.TryGetValue( boneName, out int bi ) ? bi : -1;
	}

	/// <summary>Matches hg.bone.Set(ply, name, vec, ang, layer, lerp, dt). Smaller lerp = faster (null = instant).</summary>
	public void SetBoneLayer( string aliasOrName, Vector3 pos, Angles ang, string layer = "unspecified", float? lerp = null, float? dt = null )
	{
		int bi = ResolveLayerBoneIdx( aliasOrName );
		if ( bi < 0 || bi >= _bindLocal.Length ) return;
		if ( !_layers.TryGetValue( bi, out var byLayer ) )
		{
			byLayer = new Dictionary<string, BoneLayer>( StringComparer.OrdinalIgnoreCase );
			_layers[bi] = byLayer;
		}
		byLayer.TryGetValue( layer, out var old );
		if ( lerp.HasValue )
		{
			float a = ZMath.LerpFrameTime( lerp.Value, dt ?? Math.Clamp( Time.Delta, 0.001f, 0.05f ) );
			pos = Vector3.Lerp( old.Pos, pos, a );
			ang = ZMath.SlerpAngles( old.Ang, ang, a );
		}
		byLayer[layer] = new BoneLayer { Pos = pos, Ang = ang, FrameSet = _layerFrame };
		if ( _basePoseReady ) _layersDirtyAfterBase = true;
	}

	public void ResetBoneLayers()
	{
		_layers.Clear();
		if ( _hasAnyLayerTotal && _hasLayerSum.Length > 0 ) Array.Clear( _hasLayerSum );
		_hasAnyLayerTotal = false;
		_layersDirtyAfterBase = false;
	}

	private void DecayAndSumBoneLayers( float dt, bool allowDecay )
	{
		if ( _hasAnyLayerTotal && _hasLayerSum.Length > 0 ) Array.Clear( _hasLayerSum );
		_hasAnyLayerTotal = false;
		if ( _layers.Count == 0 ) return;

		float decay = ZMath.LerpFrameTime( 0.01f, dt );
		_tmpUpdatedLayers ??= new();
		_tmpDeadLayerBones.Clear();
		int maxB = _hasLayerSum.Length;
		foreach ( var (bi, byLayer) in _layers )
		{
			if ( byLayer.Count == 0 ) { _tmpDeadLayerBones.Add( bi ); continue; }
			_tmpDeadLayers.Clear();
			_tmpUpdatedLayers.Clear();
			Vector3 sumPos = Vector3.Zero;
			Angles sumAng = Angles.Zero;
			foreach ( var kv in byLayer )
			{
				var bl = kv.Value;
				// Layers written in UpdateWeaponTransform after PrepareBasePose carry _layerFrame - 1 on the next frame.
				bool stale = bl.FrameSet < _layerFrame - 1;
				if ( allowDecay && stale )
				{
					bl.Pos = Vector3.Lerp( bl.Pos, Vector3.Zero, decay );
					bl.Ang = ZMath.SlerpAngles( bl.Ang, Angles.Zero, decay );
					if ( bl.Pos.LengthSquared < 0.0001f && MathF.Abs( bl.Ang.pitch ) + MathF.Abs( bl.Ang.yaw ) + MathF.Abs( bl.Ang.roll ) < 0.01f )
					{
						_tmpDeadLayers.Add( kv.Key );
						continue;
					}
					_tmpUpdatedLayers.Add( (kv.Key, bl) );
				}
				sumPos += bl.Pos;
				sumAng += bl.Ang;
			}
			for ( int u = 0; u < _tmpUpdatedLayers.Count; u++ )
			{
				var upd = _tmpUpdatedLayers[u];
				byLayer[upd.Key] = upd.Val;
			}
			for ( int d = 0; d < _tmpDeadLayers.Count; d++ ) byLayer.Remove( _tmpDeadLayers[d] );
			if ( byLayer.Count == 0 )
			{
				_tmpDeadLayerBones.Add( bi );
				continue;
			}
			if ( bi >= 0 && bi < maxB && (sumPos.LengthSquared > 0.00001f || MathF.Abs( sumAng.pitch ) + MathF.Abs( sumAng.yaw ) + MathF.Abs( sumAng.roll ) > 0.005f) )
			{
				_layerSumPos[bi] = sumPos;
				_layerSumAng[bi] = sumAng;
				_hasLayerSum[bi] = true;
				_hasAnyLayerTotal = true;
			}
		}
		for ( int d = 0; d < _tmpDeadLayerBones.Count; d++ ) _layers.Remove( _tmpDeadLayerBones[d] );
	}

	private static bool IsProceduralAttackGesture( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return false;
		return name.StartsWith( "range_fists", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "fists_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "range_melee", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "range_knife", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "range_slam", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "range_grenade", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "range_spear_throw", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "shove", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "zombie_attack", StringComparison.OrdinalIgnoreCase );
	}

	private void UpdateProceduralBoneLayers( float dt )
	{
		// A. Exact Z-City lean angles (sh_anim.lua:354-440):
		// +1.3 = LeanRight (Head1 moves -Y RIGHT), -1.3 = LeanLeft (Head1 moves +Y LEFT).
		// Smooth remote clients' 20 Hz synced LeanAmount via sh_anim.lua:357-361 rates.
		float targetLean = Math.Clamp( LeanAmount, -1.3f, 1.3f );
		float lean;
		if ( IsLocalViewer )
		{
			_smoothLean = targetLean;
			lean = targetLean;
		}
		else
		{
			float leanRate = MathF.Abs( targetLean ) > 0.05f ? 0.045f : 0.075f;
			_smoothLean = MathX.Lerp( _smoothLean, targetLean, ZMath.LerpFrameTime( leanRate, dt ) );
			if ( MathF.Abs( _smoothLean ) < 0.005f && MathF.Abs( targetLean ) < 0.005f ) _smoothLean = 0f;
			lean = _smoothLean;
		}
		const float amt = 0.7f;
		const float div = 0.33f;
		if ( lean < -0.01f )
		{
			float s = -lean * amt;
			if ( IsTwoHandedFirearm )
			{
				SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 0f, -10f, -20f ) * s, "lean", 0.0001f, dt );
				var sp = new Angles( -30f, -20f, 10f ) * (s * div);
				SetBoneLayer( "spine", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine1", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine2", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "head", Vector3.Zero, new Angles( 0f, 20f, 0f ) * s, "lean", 0.0001f, dt );
			}
			else
			{
				var sp = new Angles( -30f, 0f, 0f ) * (s * div);
				SetBoneLayer( "spine", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine1", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine2", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "pelvis", Vector3.Zero, sp * -1f, "lean", 0.0001f, dt );
				SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( -20f, 0f, 0f ) * s, "lean", 0.0001f, dt );
			}
		}
		else if ( lean > 0.01f )
		{
			float s = lean * amt;
			if ( IsTwoHandedFirearm )
			{
				SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 10f, 0f, 10f ) * s, "lean", 0.0001f, dt );
				var sp = new Angles( 30f, 25f, 18f ) * (s * div);
				SetBoneLayer( "spine", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine1", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine2", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "head", Vector3.Zero, new Angles( 30f, 0f, 0f ) * s, "lean", 0.0001f, dt );
			}
			else
			{
				var sp = new Angles( 35f, 0f, 0f ) * (s * div);
				SetBoneLayer( "spine", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine1", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "spine2", Vector3.Zero, sp, "lean", 0.0001f, dt );
				SetBoneLayer( "pelvis", Vector3.Zero, new Angles( -30f, 0f, 0f ) * (s * div), "lean", 0.0001f, dt );
				SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 20f, 0f, 0f ) * s, "lean", 0.0001f, dt );
			}
		}

		// B. Low-ceiling crouch hunch (sh_anim.lua:487-502 — always update while crouched so un-hunch decays smoothly at 0.2f)
		if ( IsCrouching && Scene.IsValid() )
		{
			var p = WorldPosition;
			var tr = Scene.Trace.Ray( p + Vector3.Up * 5f, p + Vector3.Up * 80f )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			float frac = tr.Hit ? MathF.Max( 1f - tr.HitPosition.Distance( p ) / 80f, 0f ) : 0f;
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, frac * (IsMoving ? 90f : 60f), 0f ), "crouch", 0.2f, dt );
			SetBoneLayer( "head", Vector3.Zero, new Angles( 0f, frac * (IsMoving ? 60f : 30f), 0f ), "crouch", 0.2f, dt );
		}

		// C. HeadTurnAway (+altlook, cl_camera.lua:804-842)
		float htRate = ZMath.LerpFrameTime2( 0.09f, dt );
		_smoothLookX = MathX.Lerp( _smoothLookX, LookAwayX, htRate );
		_smoothLookY = MathX.Lerp( _smoothLookY, LookAwayY, htRate );
		var htAng = new Angles( 0f, -_smoothLookY * 0.6f, -_smoothLookX * 0.6f );
		if ( MathF.Abs( htAng.yaw ) > 0.01f || MathF.Abs( htAng.roll ) > 0.01f )
			SetBoneLayer( "head", Vector3.Zero, htAng, "headturn" );

		// D. 3P / remote shooting recoil flinch (sh_anim.lua:218-232 — unnormalized animpos [0,0.3])
		float sinceShot = Time.Now - _recoilAnimTime;
		if ( !IsFirstPerson && sinceShot >= 0f && sinceShot < 0.3f )
		{
			float animPos = 0.3f - Math.Clamp( sinceShot, 0f, 0.3f );
			float ap = ZMath.InOutSine( animPos ) * (IsCrouching ? 0.8f : 1f) * 0.75f;
			float amtR = 15f * ap * (_recoilAnimForce / 50f) * (_recoilAnimBullets * 0.5f);
			SetBoneLayer( "spine", Vector3.Zero, new Angles( 0f, 0f, -amtR ), "shooting" );
			SetBoneLayer( "head", Vector3.Zero, new Angles( 0f, -amtR, 0f ), "shooting" );
		}

		// E. GoPro head bob (cl_camera.lua:548-553)
		if ( GoProMode )
		{
			float t = Time.Now;
			var gp = new Angles(
				MathF.Cos( t ) * MathF.Sin( t * 1.25f ) * 3f,
				AllViewPunch.pitch + MathF.Sin( t * 2f ) * MathF.Cos( t ) * 2f,
				-AllViewPunch.yaw );
			SetBoneLayer( "head", Vector3.Zero, gp, "gopro" );
		}

		// F. Procedural 3P upper-body attack gestures when m_anm/f_anm.zanim lacks native range_* / zombie_attack clips
		if ( !string.IsNullOrEmpty( GestureSeqName ) && IsProceduralAttackGesture( GestureSeqName )
			&& (_anmBank is null || _anmBank.FindSequence( GestureSeqName ) is null) )
		{
			ApplyProceduralAttackGesture( dt );
		}

		// G. 3P Victim Hit-Flinch (sharp directional impact snap + organic damped recovery on melee/fist/gunshot hits)
		float sinceHit = Time.Now - _hitFlinchTime;
		if ( !IsFirstPerson && sinceHit >= 0f && sinceHit < _hitFlinchDur )
		{
			float u = Math.Clamp( sinceHit / MathF.Max( _hitFlinchDur, 0.05f ), 0f, 1f );
			float env = u < 0.18f
				? MathF.Pow( u / 0.18f, 0.45f )
				: MathF.Pow( 1f - (u - 0.18f) / 0.82f, 1.7f );
			float f = env * _hitFlinchStrength;
			float ps = _hitFlinchPitchSign; // -1 = snap backward (frontal hit), +1 = jolt forward (hit from behind)
			float tw = MathF.Abs( _hitFlinchYaw ) > 0.05f ? _hitFlinchYaw : ((((int)(_hitFlinchTime * 100f) & 1) == 0) ? 0.55f : -0.55f);
			string z = _hitFlinchZone;
			if ( z is "head" or "neck" )
			{
				SetBoneLayer( "spine1", Vector3.Zero, new Angles( tw * 6f * f, ps * 10f * f, tw * 9f * f ), "hit_flinch" );
				SetBoneLayer( "spine2", Vector3.Zero, new Angles( tw * 9f * f, ps * 16f * f, tw * 15f * f ), "hit_flinch" );
				SetBoneLayer( "neck", Vector3.Zero, new Angles( tw * 6f * f, ps * 12f * f, tw * 10f * f ), "hit_flinch" );
				SetBoneLayer( "head", Vector3.Zero, new Angles( tw * 14f * f, ps * 34f * f, tw * 26f * f ), "hit_flinch" );
			}
			else if ( z is "stomach" or "gut" or "pelvis" )
			{
				SetBoneLayer( "spine", Vector3.Zero, new Angles( 0f, 12f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, 18f * f, tw * 6f * f ), "hit_flinch" );
				SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, 24f * f, tw * 10f * f ), "hit_flinch" );
				SetBoneLayer( "head", Vector3.Zero, new Angles( 0f, 16f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, -14f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 0f, -14f * f, 0f ), "hit_flinch" );
			}
			else if ( z is "left" or "larm" or "l_arm" )
			{
				SetBoneLayer( "spine1", Vector3.Zero, new Angles( 6f * f, ps * 10f * f, -18f * f ), "hit_flinch" );
				SetBoneLayer( "spine2", Vector3.Zero, new Angles( 10f * f, ps * 14f * f, -26f * f ), "hit_flinch" );
				SetBoneLayer( "l_clavicle", Vector3.Zero, new Angles( 0f, -14f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( -10f * f, 34f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "head", Vector3.Zero, new Angles( 8f * f, ps * 16f * f, -18f * f ), "hit_flinch" );
			}
			else if ( z is "right" or "rarm" or "r_arm" )
			{
				SetBoneLayer( "spine1", Vector3.Zero, new Angles( -6f * f, ps * 10f * f, 18f * f ), "hit_flinch" );
				SetBoneLayer( "spine2", Vector3.Zero, new Angles( -10f * f, ps * 14f * f, 26f * f ), "hit_flinch" );
				SetBoneLayer( "r_clavicle", Vector3.Zero, new Angles( 0f, -14f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 10f * f, 34f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "head", Vector3.Zero, new Angles( -8f * f, ps * 16f * f, 18f * f ), "hit_flinch" );
			}
			else
			{
				SetBoneLayer( "spine", Vector3.Zero, new Angles( 0f, ps * 10f * f, tw * 6f * f ), "hit_flinch" );
				SetBoneLayer( "spine1", Vector3.Zero, new Angles( tw * 5f * f, ps * 16f * f, tw * 14f * f ), "hit_flinch" );
				SetBoneLayer( "spine2", Vector3.Zero, new Angles( tw * 8f * f, ps * 22f * f, tw * 20f * f ), "hit_flinch" );
				SetBoneLayer( "neck", Vector3.Zero, new Angles( tw * 4f * f, ps * 8f * f, tw * 8f * f ), "hit_flinch" );
				SetBoneLayer( "head", Vector3.Zero, new Angles( tw * 6f * f, ps * 18f * f, tw * 14f * f ), "hit_flinch" );
				SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, -ps * 22f * f, 0f ), "hit_flinch" );
				SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 0f, -ps * 22f * f, 0f ), "hit_flinch" );
			}
		}

		// H. Procedural 3P upper-body reload fallback when weapon has no TPIK hands and m_anm/f_anm lacks native reload_* clips
		if ( IsReloading && !_hadNativeReloadSeq && !WeaponFingerSource.IsValid() && !RightIkEnabled && !LeftIkEnabled )
		{
			_procReloadCycle = (_procReloadCycle + dt * 0.65f) % 1f;
			float rPhase = _procReloadCycle;
			float dip = MathF.Sin( Math.Clamp( rPhase / 0.55f, 0f, 1f ) * MathF.PI );
			float rack = rPhase > 0.60f ? MathF.Sin( Math.Clamp( (rPhase - 0.60f) / 0.40f, 0f, 1f ) * MathF.PI ) : 0f;
			float cant = MathF.Sin( rPhase * MathF.PI );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, 5f * cant, -7f * cant ), "proc_reload" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 8f * cant, -12f * cant, 10f * cant ), "proc_reload" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -18f * cant, -12f * cant ), "proc_reload" );
			SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( -10f * dip, 24f * dip - 20f * rack, -14f * dip ), "proc_reload" );
			SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -30f * dip - 22f * rack, 0f ), "proc_reload" );
		}
		else
		{
			_procReloadCycle = 0f;
		}
	}

	private void ApplyProceduralAttackGesture( float dt )
	{
		if ( !string.Equals( _gestureLower, GestureSeqName, StringComparison.OrdinalIgnoreCase ) )
			_gestureLower = GestureSeqName.ToLowerInvariant();
		string g = _gestureLower;
		float dur = g switch
		{
			"range_melee2" => 0.58f,
			_ when g.StartsWith( "zombie_attack" ) => 0.55f,
			"range_fists_uppercut" or "fists_uppercut" => 0.50f,
			"range_grenade" or "range_spear_throw" => 0.48f,
			"range_slam" or "shove" or "range_melee_shove_1hand" or "range_melee_shove_2hand" => 0.45f,
			"range_melee" or "range_knife" => 0.45f,
			_ => 0.42f
		};
		if ( Time.Now < _gestureHitstopUntil )
			_gestureHitstopAccum += dt;
		float ge = (Time.Now - GestureStartTime) - _gestureHitstopAccum;
		if ( ge < 0f || ge > dur )
		{
			GestureSeqName = "";
			_gestureHitstopAccum = 0f;
			return;
		}
		float t = Math.Clamp( ge / dur, 0f, 1f );
		// Snappy windup (-0.35 -> 0) then explosive strike whip (+1.0) -> heavy follow-through recovery
		float wind = t < 0.22f ? MathF.Sin( (t / 0.22f) * MathF.PI ) : 0f;
		float hitPhase = Math.Clamp( (t - 0.14f) / 0.86f, 0f, 1f );
		float hit = t >= 0.14f ? MathF.Sin( MathF.Pow( hitPhase, 0.65f ) * MathF.PI ) : 0f;
		float env = MathF.Sin( t * MathF.PI );
		// Attenuate local 1P spine twist so torso never yanks violently underneath the eye-anchored camera
		float sp = IsFirstPerson ? 0.20f : 1f;

		if ( g is "range_fists_r" or "fists_right" )
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, 8f * hit * sp, (16f * hit - 6f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, 8f * hit * sp, (22f * hit - 8f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 12f * hit, -42f * hit + 14f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -30f * hit, 0f ), "attack_gesture" );
			SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, 15f * hit, 0f ), "attack_gesture" );
		}
		else if ( g is "range_fists_l" or "fists_left" )
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, 8f * hit * sp, (-16f * hit + 6f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, 8f * hit * sp, (-22f * hit + 8f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( -12f * hit, -42f * hit + 14f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -30f * hit, 0f ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 0f, 15f * hit, 0f ), "attack_gesture" );
		}
		else if ( g is "range_fists_uppercut" or "fists_uppercut" )
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, (10f * wind - 6f * hit) * sp, 16f * hit * sp ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, (12f * wind - 10f * hit) * sp, 24f * hit * sp ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 35f * hit - 12f * wind, -35f * hit, 0f ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -20f * hit, 0f ), "attack_gesture" );
		}
		else if ( g is "range_grenade" )
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, (12f * hit - 8f * wind) * sp, (18f * hit - 14f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, (16f * hit - 10f * wind) * sp, (26f * hit - 20f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( -22f * hit + 24f * wind, -58f * hit + 28f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -22f * hit + 18f * wind, 0f ), "attack_gesture" );
		}
		else if ( g is "range_spear_throw" )
		{
			// Crisp overhead javelin throw: coil right shoulder back, left arm guides forward, then explosive forward thrust
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, (10f * hit - 10f * wind) * sp, (20f * hit - 18f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, (14f * hit - 14f * wind) * sp, (30f * hit - 26f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( -18f * hit + 28f * wind, -62f * hit + 34f * wind, -10f * wind ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -12f * hit - 28f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( -8f * wind + 10f * hit, -28f * wind + 18f * hit, 0f ), "attack_gesture" );
			SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -16f * wind, 0f ), "attack_gesture" );
		}
		else if ( g is "range_slam" or "shove" or "range_melee_shove_1hand" or "range_melee_shove_2hand" )
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, 14f * env * sp, 0f ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, 18f * env * sp, 0f ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( 0f, -36f * env, 0f ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -28f * env, 0f ), "attack_gesture" );
			if ( g != "range_melee_shove_1hand" )
			{
				SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( 0f, -36f * env, 0f ), "attack_gesture" );
				SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -28f * env, 0f ), "attack_gesture" );
			}
		}
		else if ( g is "range_melee2" )
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, (12f * hit - 8f * wind) * sp, (18f * hit - 10f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, (20f * hit - 12f * wind) * sp, (34f * hit - 22f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( -35f * hit + 28f * wind, -45f * hit + 18f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -25f * hit, 0f ), "attack_gesture" );
			SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( -30f * hit + 24f * wind, -40f * hit + 15f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -25f * hit, 0f ), "attack_gesture" );
		}
		else if ( g.StartsWith( "zombie_attack" ) )
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, (14f * hit - 8f * wind) * sp, 0f ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, (22f * hit - 12f * wind) * sp, 0f ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( -20f * hit + 25f * wind, -48f * hit + 18f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -32f * hit, 0f ), "attack_gesture" );
			SetBoneLayer( "l_upperarm", Vector3.Zero, new Angles( -20f * hit + 25f * wind, -48f * hit + 18f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "l_forearm", Vector3.Zero, new Angles( 0f, -32f * hit, 0f ), "attack_gesture" );
		}
		else // range_melee / range_knife
		{
			SetBoneLayer( "spine1", Vector3.Zero, new Angles( 0f, 10f * hit * sp, (16f * hit - 8f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "spine2", Vector3.Zero, new Angles( 0f, 12f * hit * sp, (32f * hit - 18f * wind) * sp ), "attack_gesture" );
			SetBoneLayer( "r_upperarm", Vector3.Zero, new Angles( -25f * hit + 15f * wind, -52f * hit + 22f * wind, 0f ), "attack_gesture" );
			SetBoneLayer( "r_forearm", Vector3.Zero, new Angles( 0f, -30f * hit, 0f ), "attack_gesture" );
		}
	}

	private static BoneMergeLayout GetBoneMergeLayout( Model m )
	{
		if ( m is null ) return null;
		if ( _cacheVersion != ExpectedCacheVersion ) { ClearBindCache(); _cacheVersion = ExpectedCacheVersion; }
		if ( BoneMergeLayoutCache.TryGetValue( m, out var cached ) ) return cached;
		int n = m.BoneCount;
		if ( n <= 0 ) return null;
		var bind = GetBindModelSpace( m );
		var parent = new int[n];
		var names = new string[n];
		var bindLocal = new Transform[n];
		Array.Fill( parent, -1 );
		foreach ( var b in m.Bones.AllBones )
		{
			int i = b.Index;
			if ( i < 0 || i >= n ) continue;
			int p = b.Parent is not null ? b.Parent.Index : -1;
			parent[i] = p;
			names[i] = b.Name ?? "";
			bindLocal[i] = (p >= 0 && p < n && p != i && p < bind.Length && i < bind.Length)
				? bind[p].ToLocal( bind[i] )
				: (i < bind.Length ? bind[i] : global::Transform.Zero.WithScale( 1f ));
		}
		var topo = new int[n];
		var visited = new bool[n];
		int write = 0;
		void Visit( int idx, int depth )
		{
			if ( idx < 0 || idx >= n || visited[idx] || depth > 64 ) return;
			visited[idx] = true;
			int p = parent[idx];
			if ( p >= 0 && p < n && p != idx && !visited[p] ) Visit( p, depth + 1 );
			topo[write++] = idx;
		}
		for ( int i = 0; i < n; i++ ) Visit( i, 0 );
		var layout = new BoneMergeLayout { Topo = topo, Parent = parent, Names = names, BindLocal = bindLocal };
		BoneMergeLayoutCache[m] = layout;
		return layout;
	}

	public static Transform[] GetBindModelSpace( Model m )
	{
		if ( m is null ) return [];
		if ( _cacheVersion != ExpectedCacheVersion ) { ClearBindCache(); _cacheVersion = ExpectedCacheVersion; }
		if ( BindModelSpaceCache.TryGetValue( m, out var cached ) ) return cached;
		int n = m.BoneCount;
		var arr = new Transform[n];
		foreach ( var b in m.Bones.AllBones )
			if ( b.Index >= 0 && b.Index < n ) arr[b.Index] = b.LocalTransform;
		BindModelSpaceCache[m] = arr;
		return arr;
	}

	private void EnsureNativeBank( int vn )
	{
		if ( _anmBank is not null && _anmBankIsFemale == IsFemale && _valveToAnm.Length == vn
			&& _anmIsUpperBody.Length == _anmBank.Bones.Length && _anmBoneDelta.Length == vn )
			return;
		_anmBankIsFemale = IsFemale;
		_useNativeAnm = false;
		_useAnmRotDelta = false;
		_anmBank = ZAnimBank.GetForModel( IsFemale ? "models/f_anm.mdl" : "models/m_anm.mdl" )
			?? ZAnimBank.GetForModel( "models/m_anm.mdl" );
		_kickBank = ZAnimBank.GetForModel( IsFemale ? "models/akick/kick_anim_f.mdl" : "models/akick/kick_anim_m.mdl" );
		if ( _anmBank is null ) return;

		_valveToAnm = new int[vn];
		Array.Fill( _valveToAnm, -1 );
		int an = _anmBank.Bones.Length;
		_anmToValve = new int[an];
		Array.Fill( _anmToValve, -1 );
		int matched = 0;
		for ( int i = 0; i < vn; i++ )
		{
			if ( !string.IsNullOrEmpty( _boneNames[i] ) && _anmBank.BoneByName.TryGetValue( _boneNames[i], out int ai ) )
			{
				_valveToAnm[i] = ai;
				_anmToValve[ai] = i;
				matched++;
			}
		}
		// Engage native m_anm/f_anm for all ValveBiped humanoids incl. HeadcrabZombie (39/56), Slugcat (41/56), Protogen (43/56)
		if ( matched < 35 ) return;
		_useNativeAnm = true;

		// Build upper-body mask (Spine and all descendants — excludes Pelvis, thighs, calves, feet, toes for gestures/reloads)
		// and arm/finger mask (excludes arms/clavicles/fingers on female kick_anim_f.zanim 53-track overlay)
		_anmIsUpperBody = new bool[an];
		_anmIsArmOrFinger = new bool[an];
		int anmSpineIdx = _anmBank.BoneByName.TryGetValue( "ValveBiped.Bip01_Spine", out int spI ) ? spI : -1;
		for ( int ai = 0; ai < an; ai++ )
		{
			int cur = ai;
			int guard = 0;
			while ( cur >= 0 && guard++ < 32 )
			{
				if ( cur == anmSpineIdx ) { _anmIsUpperBody[ai] = true; break; }
				cur = _anmBank.Bones[cur].Parent;
			}
			string aname = _anmBank.Bones[ai].Name ?? "";
			if ( aname.Contains( "Clavicle", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "UpperArm", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "Forearm", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "Hand", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "Finger", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "Ulna", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "Wrist", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "Elbow", StringComparison.OrdinalIgnoreCase )
				|| aname.Contains( "Anim_Attachment_", StringComparison.OrdinalIgnoreCase ) )
				_anmIsArmOrFinger[ai] = true;
		}

		_anmPos = new Vector3[an]; _anmPrevPos = new Vector3[an];
		_anmIdleP = new Vector3[an]; _anmWalkP = new Vector3[an]; _anmRunP = new Vector3[an]; _anmCrouchP = new Vector3[an]; _anmJumpP = new Vector3[an];
		_anmRot = new Rotation[an]; _anmPrevRot = new Rotation[an];
		_anmIdleR = new Rotation[an]; _anmWalkR = new Rotation[an]; _anmRunR = new Rotation[an]; _anmCrouchR = new Rotation[an]; _anmJumpR = new Rotation[an];
		_tmpP0 = new Vector3[an]; _tmpP1 = new Vector3[an]; _tmpP2 = new Vector3[an];
		_tmpR0 = new Rotation[an]; _tmpR1 = new Rotation[an]; _tmpR2 = new Rotation[an];
		_anmBank.ResetBuffersToBind( _anmPos, _anmRot );
		_anmBank.ResetBuffersToBind( _anmPrevPos, _anmPrevRot );
		_hasPrevAnmPose = false;

		var vBind = Target.IsValid() ? GetBindModelSpace( Target.Model ) : [];
		_anmPelvisRatio = 1f;
		int pelAnm = (_pelvisV >= 0 && _pelvisV < _valveToAnm.Length) ? _valveToAnm[_pelvisV] : -1;
		if ( pelAnm >= 0 && pelAnm < _anmBank.Bones.Length && _pelvisV < vBind.Length )
		{
			float anmZ = _anmBank.Bones[pelAnm].BindPos.z;
			float tgtZ = vBind[_pelvisV].Position.z;
			if ( anmZ > 5f && tgtZ > 5f )
				_anmPelvisRatio = Math.Clamp( tgtZ / anmZ, 0.25f, 1.45f );
		}

		// Exact pelvis-relative bind-rotation delta compensation for custom-proportion models (HeadcrabZombie 91.9 deg hand, Protogen 50-101 deg arms).
		// Comparing in pelvis-relative space cancels any global root coordinate rotation between Source 1 .zanim bind pose (-Y)
		// and s&box imported .vmdl bind pose (+X), so standard ValveBiped models (male/female citizens, Combine, Metrocop, SWAT, Gordon)
		// keep _useAnmRotDelta = false and Pelvis ALWAYS keeps Rotation.Identity (zero +90 deg CCW body twist!).
		_anmBoneDelta = new Rotation[vn];
		_anmParentDeltaInv = new Rotation[vn];
		Array.Fill( _anmBoneDelta, Rotation.Identity );
		Array.Fill( _anmParentDeltaInv, Rotation.Identity );
		if ( vBind.Length >= vn && pelAnm >= 0 && pelAnm < an && _pelvisV >= 0 && _pelvisV < vn )
		{
			var anmModelRot = new Rotation[an];
			for ( int ai = 0; ai < an; ai++ )
			{
				int p = _anmBank.Bones[ai].Parent;
				anmModelRot[ai] = (p >= 0 && p < ai) ? (anmModelRot[p] * _anmBank.Bones[ai].BindRot).Normal : _anmBank.Bones[ai].BindRot;
			}
			var anmPelInv = anmModelRot[pelAnm].Inverse;
			var tgtPelInv = vBind[_pelvisV].Rotation.Inverse;
			float maxCoreDiffDeg = 0f;
			for ( int i = 0; i < vn; i++ )
			{
				if ( i == _pelvisV )
				{
					_anmBoneDelta[i] = Rotation.Identity;
					continue;
				}
				int ai = _valveToAnm[i];
				if ( ai < 0 || ai >= an ) continue;
				var anmRel = (anmPelInv * anmModelRot[ai]).Normal;
				var tgtRel = (tgtPelInv * vBind[i].Rotation).Normal;
				var d = (anmRel.Inverse * tgtRel).Normal;
				_anmBoneDelta[i] = d;
				if ( i == _spineV || i == _spine1V || i == _spine2V || i == _spine4V
					|| i == _lUpperV || i == _lForeV || i == _lHandV || i == _rUpperV || i == _rForeV || i == _rHandV
					|| i == _lCalfV || i == _rCalfV )
				{
					float deg = 2f * MathF.Acos( Math.Clamp( MathF.Abs( d.w ), 0f, 1f ) ) * (180f / MathF.PI);
					if ( deg > maxCoreDiffDeg ) maxCoreDiffDeg = deg;
				}
			}
			if ( maxCoreDiffDeg > 25f )
			{
				_useAnmRotDelta = true;
				for ( int i = 0; i < vn; i++ )
				{
					int p = _parentIdx[i];
					if ( p >= 0 && p < vn && _valveToAnm[p] >= 0 )
						_anmParentDeltaInv[i] = _anmBoneDelta[p].Inverse;
				}
			}
			else
			{
				Array.Fill( _anmBoneDelta, Rotation.Identity );
			}
		}

		_kickToAnm = [];
		if ( _kickBank is not null )
		{
			int kn = _kickBank.Bones.Length;
			_kickToAnm = new int[kn];
			Array.Fill( _kickToAnm, -1 );
			for ( int k = 0; k < kn; k++ )
				if ( _anmBank.BoneByName.TryGetValue( _kickBank.Bones[k].Name, out int ai ) )
					_kickToAnm[k] = ai;
			_tmpKickP = new Vector3[kn];
			_tmpKickR = new Rotation[kn];
		}
	}

	private void EnsureBuilt()
	{
		if ( !Target.IsValid() ) return;
		var hm = Driver.IsValid() ? Driver.Model : null;
		bool hasValidHuman = hm is not null && !hm.IsError && hm.BoneCount > 0;
		var vm = Target.Model;
		if ( vm is null || vm.IsError || vm.BoneCount <= 0 ) return;
		if ( _instanceLayoutVersion == ExpectedInstanceLayoutVersion && _cachedHuman == (hasValidHuman ? hm : null) && _cachedTarget == vm && (_boneMap.Length > 0 || _useNativeAnm || _bindLocal.Length == vm.BoneCount) )
		{
			EnsureNativeBank( vm.BoneCount );
			return;
		}

		_instanceLayoutVersion = ExpectedInstanceLayoutVersion;
		_cachedHuman = hasValidHuman ? hm : null;
		_cachedTarget = vm;
		_cachedWepModel = null;
		_anmBank = null;
		_hasLastTargetR = false;
		_hasLastTargetL = false;
		_hasFractureLh = false;

		int vn = vm.BoneCount;
		_parentIdx = new int[vn];
		_topoOrder = new int[vn];
		_bindLocal = new Transform[vn];
		_bindModelSpace = new Transform[vn];
		_worldPose = new Transform[vn];
		_preUnfakePose = new Transform[vn];
		_fpHeadUncollapsedWorld = new Transform[vn];
		_hasFpHeadUncollapsed = new bool[vn];
		_fingerCurWorld = new Transform[vn];
		_fingerTgtWorld = new Transform[vn];
		_fingerHasTgt = new bool[vn];
		_layerWorldRot = new Rotation[vn];
		_layerSumPos = new Vector3[vn];
		_layerSumAng = new Angles[vn];
		_hasLayerSum = new bool[vn];
		_hasAnyLayerTotal = false;
		_layers.Clear();
		_cachedBmChildren.Clear();
		_cachedBmChildCount = -1;
		_driverClothingChildCount = -1;
		_cachedUnfakeRagdoll = null;
		_unfakeRagdollBones = [];
		_isShrunk = new bool[vn];
		_isAmpShrunk = new bool[vn];
		_isFpHeadHidden = new bool[vn];
		_unfakeFound = new bool[vn];
		_boneNames = new string[vn];
		_isFingerBone = new int[vn];
		_valveToPairIdx = new int[vn];
		Array.Fill( _parentIdx, -1 );
		Array.Fill( _valveToPairIdx, -1 );
		_nameToIdx.Clear();

		var hBind = hasValidHuman ? GetBindModelSpace( hm ) : [];
		var vBind = GetBindModelSpace( vm );
		for ( int bi = 0; bi < vn; bi++ )
			_bindModelSpace[bi] = (bi < vBind.Length && IsValidTx( vBind[bi] )) ? vBind[bi].WithScale( 1f ) : global::Transform.Zero.WithScale( 1f );

		foreach ( var b in vm.Bones.AllBones )
		{
			int i = b.Index;
			if ( i < 0 || i >= vn ) continue;
			int p = b.Parent is not null ? b.Parent.Index : -1;
			_parentIdx[i] = p;
			_bindLocal[i] = (p >= 0 && p < vn && p != i) ? vBind[p].ToLocal( vBind[i] ) : vBind[i];
			_boneNames[i] = b.Name ?? "";
			string rawName = _boneNames[i];
			_nameToIdx[rawName] = i;
			string sanName = ZBoneUtil.Sanitize( rawName );
			if ( !ReferenceEquals( sanName, rawName ) ) _nameToIdx.TryAdd( sanName, i );
			string bn = NormalizeTpikBoneName( rawName );
			if ( !ReferenceEquals( bn, rawName ) ) _nameToIdx.TryAdd( bn, i );
			if ( bn.Equals( "ValveBiped.Bip01_L_Finger0", StringComparison.OrdinalIgnoreCase ) ) _isFingerBone[i] = 4;
			else if ( bn.Equals( "ValveBiped.Bip01_R_Finger0", StringComparison.OrdinalIgnoreCase ) ) _isFingerBone[i] = 5;
			else if ( bn.Equals( "ValveBiped.Bip01_L_Finger01", StringComparison.OrdinalIgnoreCase ) ) _isFingerBone[i] = 6;
			else if ( bn.Equals( "ValveBiped.Bip01_R_Finger01", StringComparison.OrdinalIgnoreCase ) ) _isFingerBone[i] = 7;
			else if ( bn.StartsWith( "ValveBiped.Bip01_L_Finger0", StringComparison.OrdinalIgnoreCase ) ) _isFingerBone[i] = 8;
			else if ( bn.StartsWith( "ValveBiped.Bip01_R_Finger0", StringComparison.OrdinalIgnoreCase ) ) _isFingerBone[i] = 9;
			else if ( bn.Equals( "ValveBiped.Bip01_R_Finger12", StringComparison.OrdinalIgnoreCase ) ) _isFingerBone[i] = 3;
			else if ( bn.Contains( "L_Finger", StringComparison.OrdinalIgnoreCase ) )
			{
				int fi = bn.IndexOf( "Finger", StringComparison.OrdinalIgnoreCase );
				_isFingerBone[i] = (fi >= 0 && bn.Length - fi >= 8) ? 10 : 1;
			}
			else if ( bn.Contains( "R_Finger", StringComparison.OrdinalIgnoreCase ) )
			{
				int fi = bn.IndexOf( "Finger", StringComparison.OrdinalIgnoreCase );
				_isFingerBone[i] = (fi >= 0 && bn.Length - fi >= 8) ? 11 : 2;
			}
		}

		// Build guaranteed parent-before-child topological traversal order for arbitrary .vmdl hierarchies
		var visited = new bool[vn];
		int topoWrite = 0;
		void VisitTopo( int idx, int depth )
		{
			if ( idx < 0 || idx >= vn || visited[idx] || depth > 64 ) return;
			visited[idx] = true;
			int p = _parentIdx[idx];
			if ( p >= 0 && p < vn && p != idx && !visited[p] )
				VisitTopo( p, depth + 1 );
			_topoOrder[topoWrite++] = idx;
		}
		for ( int i = 0; i < vn; i++ ) VisitTopo( i, 0 );

		var pairs = new List<BonePair>();
		if ( hasValidHuman )
		{
			foreach ( var (hn, vnName) in CorePairs )
			{
				var hb = ZBoneUtil.GetBone( hm, hn );
				var vb = ZBoneUtil.GetBone( vm, vnName );
				if ( hb is null || vb is null || hb.Index >= hBind.Length || vb.Index >= vBind.Length ) continue;
				var delta = hBind[hb.Index].Rotation.Inverse * vBind[vb.Index].Rotation;
				int pIdx = pairs.Count;
				pairs.Add( new BonePair { HumanIdx = hb.Index, ValveIdx = vb.Index, DeltaRot = delta } );
				_valveToPairIdx[vb.Index] = pIdx;
			}
		}
		_boneMap = pairs.ToArray();

		int FindV( string n ) => _nameToIdx.TryGetValue( n, out var idx ) ? idx : (_nameToIdx.TryGetValue( ZBoneUtil.Sanitize( n ), out idx ) ? idx : -1);
		_pelvisV = FindV( "ValveBiped.Bip01_Pelvis" );
		_pelvisH = hasValidHuman ? (ZBoneUtil.GetBone( hm, "pelvis" )?.Index ?? -1) : -1;
		_spineV = FindV( "ValveBiped.Bip01_Spine" );
		_spine1V = FindV( "ValveBiped.Bip01_Spine1" );
		_spine2V = FindV( "ValveBiped.Bip01_Spine2" );
		_spine4V = FindV( "ValveBiped.Bip01_Spine4" );
		_neckV = FindV( "ValveBiped.Bip01_Neck1" );
		if ( _neckV < 0 ) _neckV = _spine4V;
		_headV = FindV( "ValveBiped.Bip01_Head1" );
		if ( _headV < 0 ) _headV = FindV( "ValveBiped.HC_Body_Bone" );
		if ( _headV < 0 ) _headV = FindV( "head" );
		if ( _headV < 0 ) _headV = FindV( "Bip01_Head" );
		if ( _headV < 0 ) _headV = _spine4V;
		_canShrinkHead = _headV >= 0 && _headV != _spine4V;
		_lUpperV = FindV( "ValveBiped.Bip01_L_UpperArm" );
		_lForeV = FindV( "ValveBiped.Bip01_L_Forearm" );
		_lHandV = FindV( "ValveBiped.Bip01_L_Hand" );
		_lUlnaV = FindV( "ValveBiped.Bip01_L_Ulna" );
		_lWristV = FindV( "ValveBiped.Bip01_L_Wrist" );
		_lElbowV = FindV( "ValveBiped.Bip01_L_Elbow" );
		_rUpperV = FindV( "ValveBiped.Bip01_R_UpperArm" );
		_rForeV = FindV( "ValveBiped.Bip01_R_Forearm" );
		_rHandV = FindV( "ValveBiped.Bip01_R_Hand" );
		_rUlnaV = FindV( "ValveBiped.Bip01_R_Ulna" );
		_rWristV = FindV( "ValveBiped.Bip01_R_Wrist" );
		_rElbowV = FindV( "ValveBiped.Bip01_R_Elbow" );
		_lCalfV = FindV( "ValveBiped.Bip01_L_Calf" );
		_rCalfV = FindV( "ValveBiped.Bip01_R_Calf" );
		_rFinger12V = FindV( "ValveBiped.Bip01_R_Finger12" );

		// Per-arm exact bind lengths & model-space helper bone relationships (zero stretched elbows or pinched cuffs)
		_lUpperLen = (_lUpperV >= 0 && _lForeV >= 0) ? vBind[_lUpperV].Position.Distance( vBind[_lForeV].Position ) : 11.7f;
		_lForeLen  = (_lForeV >= 0 && _lHandV >= 0) ? vBind[_lForeV].Position.Distance( vBind[_lHandV].Position ) : 11.5f;
		_rUpperLen = (_rUpperV >= 0 && _rForeV >= 0) ? vBind[_rUpperV].Position.Distance( vBind[_rForeV].Position ) : 11.7f;
		_rForeLen  = (_rForeV >= 0 && _rHandV >= 0) ? vBind[_rForeV].Position.Distance( vBind[_rHandV].Position ) : 11.5f;
		if ( _lUpperLen < 1f ) _lUpperLen = 11.7f;
		if ( _lForeLen < 1f ) _lForeLen = 11.5f;
		if ( _rUpperLen < 1f ) _rUpperLen = 11.7f;
		if ( _rForeLen < 1f ) _rForeLen = 11.5f;

		_bindHandToForeL   = (_lHandV >= 0 && _lForeV >= 0) ? (vBind[_lHandV].Rotation.Inverse * vBind[_lForeV].Rotation).Normal : Rotation.Identity;
		_bindHandToForeR   = (_rHandV >= 0 && _rForeV >= 0) ? (vBind[_rHandV].Rotation.Inverse * vBind[_rForeV].Rotation).Normal : Rotation.Identity;
		_bindUpperToForeL  = (_lUpperV >= 0 && _lForeV >= 0) ? (vBind[_lUpperV].Rotation.Inverse * vBind[_lForeV].Rotation).Normal : Rotation.Identity;
		_bindUpperToForeR  = (_rUpperV >= 0 && _rForeV >= 0) ? (vBind[_rUpperV].Rotation.Inverse * vBind[_rForeV].Rotation).Normal : Rotation.Identity;
		_bindForeToUlnaL   = (_lForeV >= 0 && _lUlnaV >= 0) ? vBind[_lForeV].ToLocal( vBind[_lUlnaV] ) : new Transform( new Vector3( _lForeLen * 0.5f, 0f, 0f ), Rotation.Identity );
		_bindForeToWristL  = (_lForeV >= 0 && _lWristV >= 0) ? vBind[_lForeV].ToLocal( vBind[_lWristV] ) : new Transform( new Vector3( _lForeLen, 0f, 0f ), Rotation.Identity );
		_bindForeToUlnaR   = (_rForeV >= 0 && _rUlnaV >= 0) ? vBind[_rForeV].ToLocal( vBind[_rUlnaV] ) : new Transform( new Vector3( _rForeLen * 0.5f, 0f, 0f ), Rotation.Identity );
		_bindForeToWristR  = (_rForeV >= 0 && _rWristV >= 0) ? vBind[_rForeV].ToLocal( vBind[_rWristV] ) : new Transform( new Vector3( _rForeLen, 0f, 0f ), Rotation.Identity );
		_bindUpperToElbowL = (_lUpperV >= 0 && _lElbowV >= 0) ? vBind[_lUpperV].ToLocal( vBind[_lElbowV] ) : new Transform( new Vector3( _lUpperLen, 0f, 0f ), Rotation.Identity );
		_bindUpperToElbowR = (_rUpperV >= 0 && _rElbowV >= 0) ? vBind[_rUpperV].ToLocal( vBind[_rElbowV] ) : new Transform( new Vector3( _rUpperLen, 0f, 0f ), Rotation.Identity );

		_hasEyesLocal = false;
		var eyesAtt = vm.GetAttachment( "eyes" );
		if ( eyesAtt.HasValue && _headV >= 0 && _headV < vBind.Length )
		{
			var att = eyesAtt.Value;
			var headBind = vBind[_headV];
			float distToHead = att.Position.Distance( headBind.Position );
			float attLen = att.Position.Length;
			if ( distToHead <= 12f && distToHead < attLen )
			{
				// Model-space attachment (native .vmdl): convert to Head1 bone-local space
				_headToEyesLocal = headBind.ToLocal( att ).WithScale( 1f );
				_hasEyesLocal = true;
			}
			else if ( attLen >= 0.5f && attLen <= 12f )
			{
				// Already bone-local to Head1 (e.g. Source 1 mstudioattachment_t: (3.2, -3.5, 0.12))
				_headToEyesLocal = att.WithScale( 1f );
				_hasEyesLocal = true;
			}
		}

		if ( _pelvisH >= 0 && _pelvisV >= 0 && hBind[_pelvisH].Position.z > 5f && vBind[_pelvisV].Position.z > 5f )
			_pelvisHeightRatio = Math.Clamp( vBind[_pelvisV].Position.z / hBind[_pelvisH].Position.z, 0.25f, 1.45f );
		else
			_pelvisHeightRatio = 1f;

		EnsureNativeBank( vn );
	}

	public bool TryGetValveBoneWorld( string boneName, out Transform tx )
	{
		if ( !string.IsNullOrEmpty( boneName ) )
		{
			if ( !_nameToIdx.TryGetValue( boneName, out int idx )
				&& !_nameToIdx.TryGetValue( ZBoneUtil.Sanitize( boneName ), out idx ) )
			{
				if ( ZBoneUtil.NameEquals( boneName, "ValveBiped.Bip01_Neck1" ) && _neckV >= 0 )
					idx = _neckV;
				else if ( ZBoneUtil.NameEquals( boneName, "ValveBiped.Bip01_Head1" ) && _headV >= 0 )
					idx = _headV;
				else
					idx = -1;
			}
			if ( idx >= 0 && idx < _worldPose.Length && _worldPose[idx].Scale.x > 0.0001f )
			{
				tx = _worldPose[idx];
				return true;
			}
		}
		tx = global::Transform.Zero;
		return false;
	}

	/// <summary>Live eyes attachment computed directly from the animated Head1 bone (never stale bind pose).</summary>
	public bool TryGetEyesWorld( out Transform tx )
	{
		if ( _headV >= 0 && _headV < _worldPose.Length )
		{
			var h = (_headV < _hasFpHeadUncollapsed.Length && _hasFpHeadUncollapsed[_headV])
				? _fpHeadUncollapsedWorld[_headV]
				: _worldPose[_headV].WithScale( 1f );
			if ( _hasEyesLocal )
			{
				tx = h.ToWorld( _headToEyesLocal ).WithScale( 1f );
				return true;
			}
			// Exact male_07.mdl ValveBiped Head1 eyes offset: Forward(+X)=+3.2u up, Right(-Y)=+3.5u forward toward face
			tx = new Transform( h.Position + h.Rotation.Forward * 3.2f + h.Rotation.Right * 3.5f, Rotation.LookAt( h.Rotation.Right, h.Rotation.Forward ) );
			return true;
		}
		tx = global::Transform.Zero;
		return false;
	}

	public static string ToValveBoneName( string name ) => name switch
	{
		"head" => "ValveBiped.Bip01_Head1",
		"neck_0" => "ValveBiped.Bip01_Neck1",
		"spine_2" => "ValveBiped.Bip01_Spine2",
		"spine_1" => "ValveBiped.Bip01_Spine1",
		"spine_0" => "ValveBiped.Bip01_Spine",
		"pelvis" => "ValveBiped.Bip01_Pelvis",
		"hand_L" => "ValveBiped.Bip01_L_Hand",
		"hand_R" => "ValveBiped.Bip01_R_Hand",
		"arm_lower_L" => "ValveBiped.Bip01_L_Forearm",
		"arm_lower_R" => "ValveBiped.Bip01_R_Forearm",
		"arm_upper_L" => "ValveBiped.Bip01_L_UpperArm",
		"arm_upper_R" => "ValveBiped.Bip01_R_UpperArm",
		"leg_upper_L" => "ValveBiped.Bip01_L_Thigh",
		"leg_lower_L" => "ValveBiped.Bip01_L_Calf",
		"leg_upper_R" => "ValveBiped.Bip01_R_Thigh",
		"leg_lower_R" => "ValveBiped.Bip01_R_Calf",
		_ => name
	};

	private (float U, float V) MapAimParams( string aimName, float aimYaw, float aimPitch )
	{
		var table = _anmBankIsFemale ? AimBoundsFemale : AimBoundsMale;
		if ( !table.TryGetValue( aimName, out var b ) )
			b = (-48f, +48f, -55f, +55f);
		float dy = b.Ye - b.Ys;
		float dp = b.Pe - b.Ps;
		float ty = MathF.Abs( dy ) > 1e-3f ? Math.Clamp( (aimYaw - b.Ys) / dy, 0f, 1f ) : 0.5f;
		float tp = MathF.Abs( dp ) > 1e-3f ? Math.Clamp( (aimPitch - b.Ps) / dp, 0f, 1f ) : 0.5f;
		return (ty * 2f - 1f, tp * 2f - 1f);
	}

	private sealed class HoldTypeSeqSet
	{
		public string Idle, CIdle, Walk, CWalk, Run, Jump, SwimIdle, SwimMove, Aim, CrouchAim, ReloadOrig, ReloadAlt;
	}

	private static readonly Dictionary<(string Ht, bool Zombie, bool Fast, bool Fire), HoldTypeSeqSet> HoldTypeSeqCache = new();

	private static string NormalizeHoldTypeKey( string ht )
	{
		if ( string.IsNullOrEmpty( ht ) ) return "normal";
		return ht switch
		{
			"normal" or "all" or "none" or "ar2" or "rpg" or "shotgun" or "crossbow" or "pistol"
				or "revolver" or "knife" or "melee" or "melee2" or "slam" or "grenade" or "camera"
				or "physgun" or "dual" or "magic" or "fist" or "smg1" or "passive" => ht,
			"smg" => "smg1",
			"duel" => "dual",
			"fists" or "fist_block" => "fist",
			_ => NormalizeHoldTypeSlow( ht )
		};
	}

	private static string NormalizeHoldTypeSlow( string ht )
	{
		string h = ht.ToLowerInvariant();
		if ( h == "duel" ) return "dual";
		if ( h == "smg" ) return "smg1";
		if ( h is "fists" or "fist_block" ) return "fist";
		return h;
	}

	private static HoldTypeSeqSet ResolveHoldTypeSeqs( string h, bool onFire, bool fastSprint, bool isZombie )
	{
		var key = (h, isZombie, fastSprint, onFire);
		if ( HoldTypeSeqCache.TryGetValue( key, out var cached ) ) return cached;

		HoldTypeSeqSet s;
		if ( isZombie && h is "" or "none" or "normal" or "all" or "fist" or "knife" or "melee" )
		{
			string zRun = fastSprint ? "zombie_run_fast" : "zombie_run";
			s = new HoldTypeSeqSet
			{
				Idle = "zombie_idle_01", CIdle = "zombie_cidle_01",
				Walk = "zombie_walk_01", CWalk = "zombie_cwalk_01",
				Run = zRun, Jump = "jump_fist",
				SwimIdle = "swim_idle_fist", SwimMove = "swimming_fist",
				Aim = "aimlayer_revolver", CrouchAim = "aimlayer_revolver_crouch",
				ReloadOrig = "reload_fist_original", ReloadAlt = "reload_fist"
			};
		}
		else if ( h is "" or "none" or "normal" or "all" )
		{
			string run = fastSprint ? (onFire ? "run_all_panicked_01" : "run_all_02") : "run_all_01";
			s = new HoldTypeSeqSet
			{
				Idle = "idle_all_01", CIdle = "cidle_all",
				Walk = "walk_all", CWalk = "cwalk_all",
				Run = run, Jump = "jump_slam",
				SwimIdle = "swim_idle_all", SwimMove = "swimming_all",
				Aim = null, CrouchAim = null,
				ReloadOrig = "reload_pistol_original", ReloadAlt = "reload_pistol"
			};
		}
		else
		{
			string aim = h switch
			{
				"smg1" => "aimlayer_smg",
				"fist" => "aimlayer_revolver",
				"ar2" or "rpg" or "shotgun" or "crossbow" or "pistol" or "revolver" or "knife" or "melee" or "melee2" or "slam" or "camera" or "physgun" or "dual" or "magic" => $"aimlayer_{h}",
				_ => null
			};
			// Exact movement/sh_anims.lua:19-44: fast sprint / panicked run applies ONLY to {normal, slam, grenade} above 250 HU/s
			string runSeq = (h is "slam" or "grenade") && fastSprint
				? (onFire ? "run_all_panicked_01" : "run_all_02")
				: $"run_{h}";
			s = new HoldTypeSeqSet
			{
				Idle = $"idle_{h}", CIdle = $"cidle_{h}",
				Walk = $"walk_{h}", CWalk = $"cwalk_{h}",
				Run = runSeq, Jump = $"jump_{h}",
				SwimIdle = $"swim_idle_{h}", SwimMove = $"swimming_{h}",
				Aim = aim, CrouchAim = aim is not null ? $"{aim}_crouch" : null,
				ReloadOrig = $"reload_{h}_original", ReloadAlt = $"reload_{h}"
			};
		}
		HoldTypeSeqCache[key] = s;
		return s;
	}

	private void EvaluateNativeAnm( float dt )
	{
		var effVel = EffectiveVelocity;
		var flatVel = effVel.WithZ( 0f );
		float flatSpeed = flatVel.Length;
		float eyeYaw = ZMath.NormalizeAngle( EyeAngles.yaw );

		// Only resolve kick sequence when a kick is actually within its active window (zero per-frame Replace/dict work when idle)
		float kickElapsed = Time.Now - KickStartTime;
		float kickSm = Math.Clamp( KickSpeedMul, 0.5f, 3f );
		// Exact sv_legkick.lua:30-32, 211: speed = 1.5 * speedMul, stop = 1.2 * speedMul (cycle runs 0..0.80)
		float kickDur = 1.2f * kickSm;
		ZAnimBank.Sequence kSeqActive = null;
		bool kicking = false;
		if ( _kickBank is not null && kickElapsed >= 0f && kickElapsed <= kickDur )
		{
			string normKick = string.IsNullOrEmpty( KickSeqName )
				? "kick_pistol"
				: (KickSeqName.Contains( "_base", StringComparison.OrdinalIgnoreCase ) ? KickSeqName.Replace( "_base", "", StringComparison.OrdinalIgnoreCase ) : KickSeqName);
			kSeqActive = _kickBank.FindSequence( normKick ) ?? _kickBank.FindSequence( "kick_pistol" );
			kicking = kSeqActive is not null;
		}

		// Source 1 CBasePlayerAnimState m_flGoalFeetYaw (±45 deg turn lag when standing still)
		if ( !_hasGoalFeetYaw ) { _goalFeetYaw = eyeYaw; _hasGoalFeetYaw = true; }
		if ( flatSpeed > 2f || kicking || IsSwimming )
		{
			_goalFeetYaw = ZMath.ApproachAngle( _goalFeetYaw, eyeYaw, dt * 420f );
		}
		else
		{
			float diff = ZMath.AngleDifference( eyeYaw, _goalFeetYaw );
			if ( diff > 45f ) _goalFeetYaw = ZMath.NormalizeAngle( eyeYaw - 45f );
			else if ( diff < -45f ) _goalFeetYaw = ZMath.NormalizeAngle( eyeYaw + 45f );
			else if ( MathF.Abs( diff ) > 0.5f )
				_goalFeetYaw = ZMath.ApproachAngle( _goalFeetYaw, eyeYaw, dt * (IsAiming ? 180f : 45f) );
		}

		var bodyRot = Rotation.FromYaw( _goalFeetYaw );
		float targetMove = Math.Clamp( flatSpeed / 22f, 0f, 1f );
		float targetSwimMove = Math.Clamp( effVel.Length / 22f, 0f, 1f );
		float targetRun = Math.Clamp( (flatSpeed - 110f) / 105f, 0f, 1f );
		float targetCrouch = (IsCrouching && !IsSwimming) ? 1f : 0f;
		float targetAir = (!IsOnGround && !IsSwimming) ? 1f : 0f;
		float targetSwim = IsSwimming ? 1f : 0f;

		_moveBlend = ZMath.LerpFT( 0.22f, _moveBlend, targetMove, dt );
		_swimMoveBlend = ZMath.LerpFT( 0.22f, _swimMoveBlend, targetSwimMove, dt );
		_runBlend = ZMath.LerpFT( 0.18f, _runBlend, targetRun, dt );
		if ( DuckFraction >= 0f && !IsSwimming )
			_crouchBlend = Math.Clamp( DuckFraction, 0f, 1f );
		else
		{
			float crouchDur = targetCrouch > _crouchBlend ? 0.18f : 0.20f;
			_crouchBlend = ZMath.Approach( _crouchBlend, targetCrouch, dt / crouchDur );
		}
		_airBlend = ZMath.LerpFT( 0.25f, _airBlend, targetAir, dt );
		_swimBlend = ZMath.LerpFT( 0.20f, _swimBlend, targetSwim, dt );
		if ( !IsOnGround && !IsSwimming )
		{
			float airCap = effVel.z < -40f ? 0.92f : 0.55f;
			_airCycle = MathF.Min( _airCycle + dt * 0.65f, airCap );
		}
		else if ( _airBlend < 0.01f )
		{
			_airCycle = 0.05f;
		}

		// Unit-normalized horizontal movement direction (tapered gently to 0 below 30 HU/s so slow-walk/injured/ADS keeps crisp full strides without idle-cell dilution)
		float dirGain = Math.Clamp( flatSpeed / 30f, 0f, 1f );
		float invFlat = flatSpeed > 1f ? (dirGain / flatSpeed) : 0f;
		float rawU = flatSpeed > 1f ? Math.Clamp( Vector3.Dot( flatVel, bodyRot.Right ) * invFlat, -1f, 1f ) : 0f;
		float rawV = flatSpeed > 1f ? Math.Clamp( Vector3.Dot( flatVel, bodyRot.Forward ) * invFlat, -1f, 1f ) : 0f;
		_moveU = ZMath.LerpFT( 0.22f, _moveU, rawU, dt );
		_moveV = ZMath.LerpFT( 0.22f, _moveV, rawV, dt );

		string htKey = NormalizeHoldTypeKey( HoldType );
		bool canFastSprint = htKey is "" or "none" or "normal" or "all" or "slam" or "grenade";
		bool fastSprintTier = canFastSprint && (_lastFastSprint ? flatSpeed > 235f : flatSpeed > 255f);
		bool htChanged = !string.Equals( htKey, _lastHoldType, StringComparison.OrdinalIgnoreCase ) || fastSprintTier != _lastFastSprint;
		if ( htChanged )
		{
			if ( !string.IsNullOrEmpty( _lastHoldType ) )
			{
				Array.Copy( _anmPos, _anmPrevPos, _anmPos.Length );
				Array.Copy( _anmRot, _anmPrevRot, _anmRot.Length );
				_hasPrevAnmPose = true;
				_htBlendStart = Time.Now;
			}
			_lastHoldType = htKey;
			_lastFastSprint = fastSprintTier;
		}

		bool seqFastSprint = fastSprintTier || (IsZombie && flatSpeed > 250f);
		var seqs = ResolveHoldTypeSeqs( htKey, IsOnFire, seqFastSprint, IsZombie );
		var bank = _anmBank;

		var idleSeq = bank.FindSequence( seqs.Idle ) ?? (IsZombie ? bank.FindSequence( "idle_fist" ) : null) ?? bank.FindSequence( "idle_all_01" );
		float idleDur = idleSeq is { Duration: > 0.1f } ? idleSeq.Duration : 3f;
		_idleCycle = (_idleCycle + dt / idleDur) % 1f;

		// 1. Standing idle & crouched idle
		bank.ResetBuffersToBind( _anmIdleP, _anmIdleR );
		bank.SampleSequenceInto( idleSeq, _idleCycle, _anmIdleP, _anmIdleR, 1f );
		if ( _crouchBlend > 0.001f )
		{
			var cidleSeq = bank.FindSequence( seqs.CIdle ) ?? (IsZombie ? bank.FindSequence( "cidle_fist" ) : null) ?? bank.FindSequence( "cidle_all" );
			bank.ResetBuffersToBind( _anmCrouchP, _anmCrouchR );
			bank.SampleSequenceInto( cidleSeq, _idleCycle, _anmCrouchP, _anmCrouchR, 1f );
			ZAnimBank.BlendBuffers( _anmIdleP, _anmIdleR, _anmCrouchP, _anmCrouchR, _crouchBlend );
		}

		Array.Copy( _anmIdleP, _anmPos, _anmPos.Length );
		Array.Copy( _anmIdleR, _anmRot, _anmRot.Length );

		// 2. 3x3 directional locomotion (walk / run / cwalk) with adaptive velocity-matched cycle rate
		if ( _moveBlend > 0.001f && _swimBlend < 0.999f )
		{
			float avgDur = 0.85f;
			if ( _crouchBlend < 0.999f )
			{
				string wGrid = bank.HasGrid3x3( seqs.Walk ) ? seqs.Walk : (IsZombie && bank.HasGrid3x3( "walk_fist" ) ? "walk_fist" : "walk_all");
				avgDur = bank.SampleGrid3x3( wGrid, _moveU, _moveV, _locoCycle, _anmWalkP, _anmWalkR, _tmpP0, _tmpR0, _tmpP1, _tmpR1, _tmpP2, _tmpR2 );
				if ( _runBlend > 0.001f )
				{
					string rGrid = bank.HasGrid3x3( seqs.Run ) ? seqs.Run : (IsZombie && bank.HasGrid3x3( "run_fist" ) ? "run_fist" : "run_all_01");
					float rDur = bank.SampleGrid3x3( rGrid, _moveU, _moveV, _locoCycle, _anmRunP, _anmRunR, _tmpP0, _tmpR0, _tmpP1, _tmpR1, _tmpP2, _tmpR2 );
					ZAnimBank.BlendBuffers( _anmWalkP, _anmWalkR, _anmRunP, _anmRunR, _runBlend );
					avgDur = MathX.Lerp( avgDur, rDur, _runBlend );
				}
			}
			if ( _crouchBlend > 0.001f )
			{
				string cwGrid = bank.HasGrid3x3( seqs.CWalk ) ? seqs.CWalk : (IsZombie && bank.HasGrid3x3( "cwalk_fist" ) ? "cwalk_fist" : "cwalk_all");
				float cwDur = bank.SampleGrid3x3( cwGrid, _moveU, _moveV, _locoCycle, _anmCrouchP, _anmCrouchR, _tmpP0, _tmpR0, _tmpP1, _tmpR1, _tmpP2, _tmpR2 );
				if ( _crouchBlend >= 0.999f )
				{
					Array.Copy( _anmCrouchP, _anmWalkP, _anmCrouchP.Length );
					Array.Copy( _anmCrouchR, _anmWalkR, _anmCrouchR.Length );
					avgDur = cwDur;
				}
				else
				{
					ZAnimBank.BlendBuffers( _anmWalkP, _anmWalkR, _anmCrouchP, _anmCrouchR, _crouchBlend );
					avgDur = MathX.Lerp( avgDur, cwDur, _crouchBlend );
				}
			}

			// Exact directional native ground speed (HU/s) for Source 1 m_anm/f_anm walk/cwalk/run/run_all_02 strides:
			// Adapts smoothly & proportionally to actual horizontal speed across sprint, walk, slow-walk, ADS, strafe, backpedal, crouch, fatigue & injury!
			float absU = MathF.Abs( _moveU );
			float absV = MathF.Abs( _moveV );
			float uvSum = absU + absV;
			float strafeFrac = uvSum > 0.01f ? (absU / uvSum) : 0f;
			float backFrac = (uvSum > 0.01f && _moveV < 0f) ? (absV / uvSum) : 0f;
			float fwdFrac = MathF.Max( 0f, 1f - strafeFrac - backFrac );

			float walkNative = fwdFrac * 88f + backFrac * 76f + strafeFrac * 74f;
			float crouchNative = fwdFrac * 62f + backFrac * 54f + strafeFrac * 56f;
			float runNative = seqFastSprint
				? (fwdFrac * 315f + backFrac * 245f + strafeFrac * 235f)
				: (fwdFrac * 265f + backFrac * 215f + strafeFrac * 205f);
			float standNative = MathX.Lerp( walkNative, runNative, _runBlend );
			float nativeSpd = MathX.Lerp( standNative, crouchNative, _crouchBlend ) * Math.Clamp( _anmPelvisRatio, 0.55f, 1.25f );

			float targetRate = Math.Clamp( flatSpeed / MathF.Max( nativeSpd, 30f ), 0.18f, 1.55f );
			_locoRate = ZMath.LerpFT( 0.25f, _locoRate, targetRate, dt );
			_locoCycle = (_locoCycle + dt * _locoRate / MathF.Max( avgDur, 0.25f )) % 1f;
			ZAnimBank.BlendBuffers( _anmPos, _anmRot, _anmWalkP, _anmWalkR, _moveBlend );
		}
		else
		{
			_locoRate = ZMath.LerpFT( 0.20f, _locoRate, 0.5f, dt );
		}

		// 2b. Swimming idle & directional swim grid (dedicated _swimCycle + adaptive 3D swim velocity)
		if ( _swimBlend > 0.001f )
		{
			var sIdleSeq = bank.FindSequence( seqs.SwimIdle ) ?? bank.FindSequence( "swim_idle_all" );
			bank.ResetBuffersToBind( _anmJumpP, _anmJumpR );
			if ( sIdleSeq is not null )
				bank.SampleSequenceInto( sIdleSeq, _idleCycle, _anmJumpP, _anmJumpR, 1f );
			if ( _swimMoveBlend > 0.001f )
			{
				string sGrid = bank.HasGrid3x3( seqs.SwimMove ) ? seqs.SwimMove : "swimming_all";
				if ( bank.HasGrid3x3( sGrid ) )
				{
					float su = _moveU;
					float sv = (flatSpeed < 8f && MathF.Abs( effVel.z ) > 4f) ? Math.Clamp( MathF.Abs( effVel.z ) / 75f, 0.35f, 1f ) : _moveV;
					float sDur = bank.SampleGrid3x3( sGrid, su, sv, _swimCycle, _anmWalkP, _anmWalkR, _tmpP0, _tmpR0, _tmpP1, _tmpR1, _tmpP2, _tmpR2 );
					float swimRate = Math.Clamp( effVel.Length / 110f, 0.25f, 1.45f );
					_swimCycle = (_swimCycle + dt * swimRate / MathF.Max( sDur, 0.4f )) % 1f;
					ZAnimBank.BlendBuffers( _anmJumpP, _anmJumpR, _anmWalkP, _anmWalkR, _swimMoveBlend );
				}
			}
			ZAnimBank.BlendBuffers( _anmPos, _anmRot, _anmJumpP, _anmJumpR, _swimBlend );
		}

		// 3. Airborne jump pose
		if ( _airBlend > 0.001f )
		{
			var jSeq = bank.FindSequence( seqs.Jump ) ?? bank.FindSequence( "jump_slam" ) ?? bank.FindSequence( "jump_passive" );
			if ( jSeq is not null )
			{
				bank.ResetBuffersToBind( _anmJumpP, _anmJumpR );
				bank.SampleSequenceInto( jSeq, _airCycle, _anmJumpP, _anmJumpR, 1f );
				ZAnimBank.BlendBuffers( _anmPos, _anmRot, _anmJumpP, _anmJumpR, _airBlend );
			}
		}

		// 4. Holdtype cross-fade (strictly upper-body masked while moving so running Pelvis & legs NEVER freeze mid-stride!)
		if ( _hasPrevAnmPose )
		{
			float ba = Math.Clamp( (Time.Now - _htBlendStart) / 0.24f, 0f, 1f );
			if ( ba >= 0.999f ) _hasPrevAnmPose = false;
			else
			{
				float ease = ZMath.InOutSine( ba );
				bool upperOnly = flatSpeed > 5f || _moveBlend > 0.05f || _airBlend > 0.05f || _swimBlend > 0.05f;
				for ( int i = 0; i < _anmPos.Length; i++ )
				{
					if ( upperOnly && i < _anmIsUpperBody.Length && !_anmIsUpperBody[i] ) continue;
					_anmPos[i] = Vector3.Lerp( _anmPrevPos[i], _anmPos[i], ease );
					_anmRot[i] = Rotation.Slerp( _anmPrevRot[i], _anmRot[i], ease );
				}
			}
		}

		// 5. Additive 3x3 aimlayer using exact Source 1 m_anm/f_anm.mdl paramstart/paramend (fixes all 6 inverted-yaw grids!)
		float aimYaw = ZMath.AngleDifference( eyeYaw, _goalFeetYaw );
		if ( htKey == "fist" ) aimYaw *= 0.65f; // keep raised-fist left hand from dragging across chest at extreme left yaw
		float aimPitch = ZMath.NormalizeAngle( EyeAngles.pitch );
		bool appliedAim = false;
		if ( !string.IsNullOrEmpty( seqs.Aim ) && bank.HasGrid3x3( seqs.Aim ) )
		{
			bool hasCrouchAim = _crouchBlend > 0.01f && !string.IsNullOrEmpty( seqs.CrouchAim ) && bank.HasGrid3x3( seqs.CrouchAim );
			if ( hasCrouchAim )
			{
				if ( _crouchBlend < 0.99f )
				{
					var (auS, avS) = MapAimParams( seqs.Aim, aimYaw, aimPitch );
					bank.ApplyDeltaGrid3x3( seqs.Aim, auS, avS, 1f - _crouchBlend, _anmPos, _anmRot );
				}
				var (auC, avC) = MapAimParams( seqs.CrouchAim, aimYaw, aimPitch );
				bank.ApplyDeltaGrid3x3( seqs.CrouchAim, auC, avC, _crouchBlend, _anmPos, _anmRot );
			}
			else
			{
				var (au, av) = MapAimParams( seqs.Aim, aimYaw, aimPitch );
				bank.ApplyDeltaGrid3x3( seqs.Aim, au, av, 1f, _anmPos, _anmRot );
			}
			appliedAim = true;
		}
		_applyUnarmedLook = false;
		if ( !appliedAim )
		{
			// Exact Valve m_anm.mdl pose-parameter bounds: head_pitch [-60, +60], head_yaw [-75, +75]
			_applyUnarmedLook = true;
			_unarmedPitchDeg = Math.Clamp( aimPitch, -60f, 60f );
			_unarmedYawDeg = Math.Clamp( aimYaw, -75f, 75f );
		}

		// 5b. Upper-body reload overlay when m_anm/f_anm.zanim contains reload_<ht>_original and weapon has no live animated TPIK hands
		_hadNativeReloadSeq = false;
		if ( IsReloading && !WeaponFingerSource.IsValid() )
		{
			var rSeq = bank.FindSequence( seqs.ReloadOrig ) ?? bank.FindSequence( seqs.ReloadAlt );
			if ( rSeq is not null && rSeq.Duration > 0.05f )
			{
				_hadNativeReloadSeq = true;
				_reloadOverlayCycle = (_reloadOverlayCycle + dt / rSeq.Duration) % 1f;
				bank.SampleSequenceInto( rSeq, _reloadOverlayCycle, _anmPos, _anmRot, 1f, _anmIsUpperBody );
			}
		}
		else
		{
			_reloadOverlayCycle = 0f;
		}

		// 6. One-shot gesture overlay (strictly upper-body masked so full-body *_original clips NEVER overwrite Pelvis/legs!)
		_suppressLeftIkForGesture = false;
		if ( !string.IsNullOrEmpty( GestureSeqName ) )
		{
			float ge = Time.Now - GestureStartTime;
			var gSeq = bank.FindSequence( GestureSeqName );
			if ( gSeq is null )
			{
				// Keep procedural 3P attack gestures alive for UpdateProceduralBoneLayers()
				if ( !IsProceduralAttackGesture( GestureSeqName ) )
					GestureSeqName = "";
			}
			else
			{
				float gDur = gSeq.Duration > 0.05f ? gSeq.Duration : 2.0f;
				if ( ge > gDur )
				{
					GestureSeqName = "";
				}
				else if ( ge >= 0f )
				{
					float w = Math.Clamp( ge / 0.12f, 0f, 1f ) * Math.Clamp( (gDur - ge) / 0.2f, 0f, 1f );
					float gc = gSeq.Duration > 0.05f ? Math.Clamp( ge / gSeq.Duration, 0f, 1f ) : 0f;
					bool fullBodyAllowed = !IsCrouching && flatSpeed < 5f && IsOnGround && !IsSwimming
						&& (GestureSeqName.Equals( "gesture_bow", StringComparison.OrdinalIgnoreCase )
							|| GestureSeqName.Equals( "idle_all_cower", StringComparison.OrdinalIgnoreCase )
							|| GestureSeqName.Equals( "seq_cower", StringComparison.OrdinalIgnoreCase ));
					bank.SampleSequenceInto( gSeq, gc, _anmPos, _anmRot, w, fullBodyAllowed ? null : _anmIsUpperBody );
					if ( TauntLeftHandGestures.Contains( GestureSeqName ) && w > 0.05f )
						_suppressLeftIkForGesture = true;
				}
			}
		}

		// 7. One-shot authentic kick_anim_m/f overlay (exact sv_legkick.lua 0..0.80 cycle; skips arm/finger tracks on 53-track female kick)
		if ( kicking )
		{
			float w = Math.Clamp( kickElapsed / 0.07f, 0f, 1f ) * Math.Clamp( (kickDur - kickElapsed) / 0.16f, 0f, 1f );
			float kc = Math.Clamp( kickElapsed / (1.5f * kickSm), 0f, 0.80f );
			_kickBank.ResetBuffersToBind( _tmpKickP, _tmpKickR );
			_kickBank.SampleSequenceInto( kSeqActive, kc, _tmpKickP, _tmpKickR, 1f );
			for ( int t = 0; t < kSeqActive.Tracks.Length; t++ )
			{
				int k = kSeqActive.Tracks[t].BoneIdx;
				if ( k < 0 || k >= _kickToAnm.Length ) continue;
				int ai = _kickToAnm[k];
				if ( ai < 0 || ai >= _anmPos.Length ) continue;
				if ( ai < _anmIsArmOrFinger.Length && _anmIsArmOrFinger[ai] ) continue;
				var targetPos = (ai == 0)
					? _tmpKickP[k]
					: _anmBank.Bones[ai].BindPos + (_tmpKickP[k] - _kickBank.Bones[k].BindPos);
				_anmPos[ai] = Vector3.Lerp( _anmPos[ai], targetPos, w );
				_anmRot[ai] = Rotation.Slerp( _anmRot[ai], _tmpKickR[k], w );
			}
		}
	}

	private void BuildWorldPose( Transform rootTx )
	{
		int vn = _bindLocal.Length;
		Array.Clear( _isShrunk );
		Array.Clear( _isAmpShrunk );
		Array.Clear( _isFpHeadHidden );
		Array.Clear( _hasFpHeadUncollapsed );

		if ( _useNativeAnm )
		{
			for ( int t = 0; t < vn; t++ )
			{
				int i = _topoOrder[t];
				int p = _parentIdx[i];
				bool hasParent = p >= 0 && p < vn && p != i;
				var pTx = hasParent ? _worldPose[p] : rootTx;
				bool ampShrunk = hasParent && _isAmpShrunk[p];
				if ( (i == _headV && _canShrinkHead && AmpHead)
					|| (i == _lForeV && AmpLArm)
					|| (i == _rForeV && AmpRArm)
					|| (i == _lCalfV && AmpLLeg)
					|| (i == _rCalfV && AmpRLeg) )
					ampShrunk = true;
				bool fpHead = (hasParent && _isFpHeadHidden[p]) || (i == _headV && _canShrinkHead && IsFirstPerson);
				bool shrunk = ampShrunk || fpHead;
				_isAmpShrunk[i] = ampShrunk;
				_isFpHeadHidden[i] = fpHead;
				_isShrunk[i] = shrunk;

				int ai = i < _valveToAnm.Length ? _valveToAnm[i] : -1;
				Transform local;
				if ( ai >= 0 && ai < _anmPos.Length )
				{
					// Exact Source 1 $includemodel retarget: preserve target model's bind bone lengths and scale translation deltas proportionally!
					var localPos = (i == _pelvisV || !hasParent)
						? (_anmPos[ai] * _anmPelvisRatio)
						: (_bindLocal[i].Position + (_anmPos[ai] - _anmBank.Bones[ai].BindPos) * _anmPelvisRatio);
					var localRot = (_useAnmRotDelta && i < _anmBoneDelta.Length)
						? (_anmParentDeltaInv[i] * _anmRot[ai] * _anmBoneDelta[i]).Normal
						: _anmRot[ai];
					local = new Transform( localPos, localRot, 1f );
				}
				else
				{
					local = _bindLocal[i];
				}
				if ( _hasAnyLayerTotal && _hasLayerSum[i] )
				{
					local = new Transform( local.Position + _layerSumPos[i], (local.Rotation * ZMath.BoneManipRotation( _layerSumAng[i] )).Normal, 1f );
				}
				int fg = _isFingerBone[i];
				if ( fg != 0 && !shrunk )
					local = ApplyProceduralFingerCurl( local, fg );
				// Collapse descendants of shrunk ancestors (Head1 hair/jaw/ears/visor or amputated stumps) cleanly into parent pivot!
				bool collapseToParent = hasParent && pTx.Scale.x < 0.05f;
				var tx = collapseToParent ? pTx.ToWorld( local ) : pTx.WithScale( 1f ).ToWorld( local );
				tx.Scale = shrunk ? 0.001f : (i == _spine2V ? BreathScale : 1f);
				_worldPose[i] = tx;
				if ( fpHead && !ampShrunk )
				{
					var spTx = hasParent ? (_hasFpHeadUncollapsed[p] ? _fpHeadUncollapsedWorld[p] : pTx) : rootTx;
					_fpHeadUncollapsedWorld[i] = spTx.WithScale( 1f ).ToWorld( local ).WithScale( 1f );
					_hasFpHeadUncollapsed[i] = true;
				}
			}
			if ( _applyUnarmedLook && (MathF.Abs( _unarmedPitchDeg ) > 0.05f || MathF.Abs( _unarmedYawDeg ) > 0.05f) )
			{
				var rr = rootTx.Rotation;
				void ApplyCharTilt( int bi, float fracP, float fracY )
				{
					if ( bi < 0 || bi >= vn ) return;
					var dRot = (Rotation.FromAxis( rr.Up, _unarmedYawDeg * fracY ) * Rotation.FromAxis( rr.Left, _unarmedPitchDeg * fracP )).Normal;
					var pivot = _worldPose[bi].Position;
					_worldPose[bi] = _worldPose[bi].WithRotation( (dRot * _worldPose[bi].Rotation).Normal );
					if ( _hasFpHeadUncollapsed[bi] )
						_fpHeadUncollapsedWorld[bi] = _fpHeadUncollapsedWorld[bi].WithRotation( (dRot * _fpHeadUncollapsedWorld[bi].Rotation).Normal );
					for ( int c = 0; c < vn; c++ )
					{
						if ( c == bi || !IsDescendantOf( c, bi ) ) continue;
						var ct = _worldPose[c];
						_worldPose[c] = new Transform( pivot + dRot * (ct.Position - pivot), (dRot * ct.Rotation).Normal, ct.Scale );
						if ( _hasFpHeadUncollapsed[c] )
						{
							var su = _fpHeadUncollapsedWorld[c];
							_fpHeadUncollapsedWorld[c] = new Transform( pivot + dRot * (su.Position - pivot), (dRot * su.Rotation).Normal, 1f );
						}
					}
				}
				// Exact Valve m_anm.ani a_head_rot_dwn/up/lt/rt distribution: Spine2/Spine4 ~1 deg, Neck1 0 deg (keeps hg.eye at head height, NEVER plunging into chest!), Head1 24 deg pitch / 43 deg yaw.
				ApplyCharTilt( _spine2V, 0.015f, 0.015f );
				ApplyCharTilt( _spine4V, 0.015f, 0.015f );
				ApplyCharTilt( _headV, 0.40f, 0.58f );
			}
			return;
		}

		// Fallback: retarget from Driver (citizen_human_male) — or upright bind-pose skeleton when Driver.BoneWorldTransforms is empty (e.g. hidden Driver / missing .zanim)
		var hWorld = Driver.IsValid() ? Driver.BoneWorldTransforms : [];
		bool hasDriverBones = hWorld.Length > 0;
		for ( int t = 0; t < vn; t++ )
		{
			int i = _topoOrder[t];
			int p = _parentIdx[i];
			bool hasParent = p >= 0 && p < vn && p != i;
			var pTx = hasParent ? _worldPose[p] : rootTx;
			bool ampShrunk = hasParent && _isAmpShrunk[p];
			if ( (i == _headV && _canShrinkHead && AmpHead)
				|| (i == _lForeV && AmpLArm)
				|| (i == _rForeV && AmpRArm)
				|| (i == _lCalfV && AmpLLeg)
				|| (i == _rCalfV && AmpRLeg) )
				ampShrunk = true;
			bool fpHead = (hasParent && _isFpHeadHidden[p]) || (i == _headV && _canShrinkHead && IsFirstPerson);
			bool shrunk = ampShrunk || fpHead;
			_isAmpShrunk[i] = ampShrunk;
			_isFpHeadHidden[i] = fpHead;
			_isShrunk[i] = shrunk;

			int pairIdx = hasDriverBones ? _valveToPairIdx[i] : -1;
			var parentLayerRot = hasParent ? _layerWorldRot[p] : Rotation.Identity;
			bool collapseToParent = hasParent && pTx.Scale.x < 0.05f;
			Transform tx;
			if ( pairIdx >= 0 )
			{
				var bp = _boneMap[pairIdx];
				var ht = bp.HumanIdx < hWorld.Length ? hWorld[bp.HumanIdx] : rootTx;
				var rot = (parentLayerRot * (ht.Rotation * bp.DeltaRot)).Normal;
				Vector3 pos;
				if ( i == _pelvisV || !hasParent )
				{
					var localP = rootTx.PointToLocal( ht.Position );
					localP.z *= _pelvisHeightRatio;
					pos = rootTx.PointToWorld( localP );
				}
				else
				{
					pos = collapseToParent ? pTx.PointToWorld( _bindLocal[i].Position ) : pTx.WithScale( 1f ).PointToWorld( _bindLocal[i].Position );
				}
				if ( _hasAnyLayerTotal && _hasLayerSum[i] )
				{
					var localDelta = ZMath.BoneManipRotation( _layerSumAng[i] );
					var worldDelta = rot * localDelta * rot.Inverse;
					// Exact sh_bonemethods.lua:360: ManipulateBonePosition is in PARENT bone space
					pos += (hasParent ? pTx.Rotation : rootTx.Rotation) * (collapseToParent ? _layerSumPos[i] * pTx.Scale.x : _layerSumPos[i]);
					rot = (worldDelta * rot).Normal;
					_layerWorldRot[i] = (worldDelta * parentLayerRot).Normal;
				}
				else
				{
					_layerWorldRot[i] = parentLayerRot;
				}
				tx = new Transform( pos, rot, shrunk ? 0.001f : (i == _spine2V ? BreathScale : 1f) );
				if ( fpHead && !ampShrunk )
				{
					var spTx = hasParent ? (_hasFpHeadUncollapsed[p] ? _fpHeadUncollapsedWorld[p] : pTx) : rootTx;
					var uPos = (i == _pelvisV || !hasParent) ? pos : spTx.WithScale( 1f ).PointToWorld( _bindLocal[i].Position );
					_fpHeadUncollapsedWorld[i] = new Transform( uPos, rot, 1f );
					_hasFpHeadUncollapsed[i] = true;
				}
			}
			else
			{
				var local = _bindLocal[i];
				if ( _hasAnyLayerTotal && _hasLayerSum[i] )
				{
					var localDelta = ZMath.BoneManipRotation( _layerSumAng[i] );
					local = new Transform( local.Position + _layerSumPos[i], (local.Rotation * localDelta).Normal, local.Scale );
					var preRot = pTx.Rotation * _bindLocal[i].Rotation;
					_layerWorldRot[i] = ((preRot * localDelta * preRot.Inverse) * parentLayerRot).Normal;
				}
				else
				{
					_layerWorldRot[i] = parentLayerRot;
				}
				int fg = _isFingerBone[i];
				if ( fg != 0 && !shrunk )
					local = ApplyProceduralFingerCurl( local, fg );
				tx = collapseToParent ? pTx.ToWorld( local ) : pTx.WithScale( 1f ).ToWorld( local );
				tx.Scale = shrunk ? 0.001f : 1f;
				if ( fpHead && !ampShrunk )
				{
					var spTx = hasParent ? (_hasFpHeadUncollapsed[p] ? _fpHeadUncollapsedWorld[p] : pTx) : rootTx;
					_fpHeadUncollapsedWorld[i] = spTx.WithScale( 1f ).ToWorld( local ).WithScale( 1f );
					_hasFpHeadUncollapsed[i] = true;
				}
			}
			_worldPose[i] = tx;
		}
		if ( !hasDriverBones )
		{
			// Keep upper-body pitch/yaw look responsive even when falling back without .zanim or Driver bones
			float fbPitch = Math.Clamp( ZMath.NormalizeAngle( EyeAngles.pitch ), -60f, 60f );
			float fbYaw = Math.Clamp( ZMath.AngleDifference( ZMath.NormalizeAngle( EyeAngles.yaw ), _goalFeetYaw ), -75f, 75f );
			if ( MathF.Abs( fbPitch ) > 0.05f || MathF.Abs( fbYaw ) > 0.05f )
			{
				var rr = rootTx.Rotation;
				void ApplyFbTilt( int bi, float fracP, float fracY )
				{
					if ( bi < 0 || bi >= vn ) return;
					var dRot = (Rotation.FromAxis( rr.Up, fbYaw * fracY ) * Rotation.FromAxis( rr.Left, fbPitch * fracP )).Normal;
					var pivot = _worldPose[bi].Position;
					_worldPose[bi] = _worldPose[bi].WithRotation( (dRot * _worldPose[bi].Rotation).Normal );
					if ( _hasFpHeadUncollapsed[bi] )
						_fpHeadUncollapsedWorld[bi] = _fpHeadUncollapsedWorld[bi].WithRotation( (dRot * _fpHeadUncollapsedWorld[bi].Rotation).Normal );
					for ( int c = 0; c < vn; c++ )
					{
						if ( c == bi || !IsDescendantOf( c, bi ) ) continue;
						var ct = _worldPose[c];
						_worldPose[c] = new Transform( pivot + dRot * (ct.Position - pivot), (dRot * ct.Rotation).Normal, ct.Scale );
						if ( _hasFpHeadUncollapsed[c] )
						{
							var su = _fpHeadUncollapsedWorld[c];
							_fpHeadUncollapsedWorld[c] = new Transform( pivot + dRot * (su.Position - pivot), (dRot * su.Rotation).Normal, 1f );
						}
					}
				}
				ApplyFbTilt( _spine2V, 0.15f, 0.15f );
				ApplyFbTilt( _spine4V, 0.15f, 0.15f );
				ApplyFbTilt( _headV, 0.40f, 0.55f );
			}
		}
	}

	private bool EnsureFpShadowProxy( bool want )
	{
		if ( !want || !Target.IsValid() || Target.Model is null || Target.Model.IsError )
		{
			if ( _fpShadowGo.IsValid() ) _fpShadowGo.Enabled = false;
			return false;
		}
		if ( !_fpShadowGo.IsValid() || !_fpShadowSmr.IsValid() )
		{
			_fpShadowGo = new GameObject( true, "GModBodyShadowProxy" ) { Parent = GameObject, NetworkMode = NetworkMode.Never };
			_fpShadowGo.Tags.Add( "playerbody" );
			_fpShadowGo.Tags.Add( "localplayerbody" );
			_fpShadowSmr = _fpShadowGo.AddComponent<SkinnedModelRenderer>();
			_fpShadowSmr.UseAnimGraph = false;
			_fpShadowSmr.CreateBoneObjects = false;
			_fpShadowSmr.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
		}
		if ( _fpShadowSmr.Model != Target.Model )
		{
			_fpShadowSmr.SceneModel?.ClearBoneOverrides();
			_fpShadowSmr.Model = Target.Model;
			_fpShadowSmr.SceneModel?.ClearBoneOverrides();
		}
		_fpShadowSmr.BodyGroups = Target.BodyGroups;
		_fpShadowSmr.MaterialGroup = Target.MaterialGroup;
		_fpShadowSmr.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
		_fpShadowGo.Enabled = true;
		_fpShadowSmr.WorldTransform = Target.WorldTransform;
		return _fpShadowSmr.SceneModel is not null && (_fpShadowSmr.SceneModel.Model?.BoneCount ?? 0) > 0;
	}

	/// <summary>Phase 1: evaluate base skeleton + layered ManipulateBoneAngles before camera &amp; weapon run.</summary>
	public void PrepareBasePose()
	{
		_basePoseReady = false;
		_layersDirtyAfterBase = false;
		if ( !Target.IsValid() )
		{
			_wasHidden = true;
			if ( _fpShadowGo.IsValid() ) _fpShadowGo.Enabled = false;
			return;
		}
		EnsureBuilt();

		bool built = HasActiveTarget && (_useNativeAnm || _boneMap.Length > 0 || _bindLocal.Length > 0);
		bool active = !HideAll && built;
		if ( Driver.IsValid() )
		{
			if ( Driver.SceneModel is not null )
				Driver.SceneModel.RenderingEnabled = !built && !HideAll && !IsFirstPerson;
			if ( built )
			{
				Driver.RenderType = ModelRenderer.ShadowRenderType.Off;
				int drvChildCnt = Driver.GameObject.Children.Count;
				if ( drvChildCnt != _driverClothingChildCount )
				{
					_driverClothingChildCount = drvChildCnt;
					foreach ( var ch in Driver.GameObject.Children )
						if ( ch.IsValid() && ch.Tags.Has( "clothing" ) ) ch.Enabled = false;
				}
			}
		}

		Target.Enabled = active;
		if ( !active || Target.SceneModel is null )
		{
			_wasHidden = true;
			if ( _fpShadowGo.IsValid() ) _fpShadowGo.Enabled = false;
			return;
		}

		// Clean state reset on fake-ragdoll exit / respawn (matches sh_bonemethods.lua:87 "Player Getup" reset)
		if ( _wasHidden )
		{
			_wasHidden = false;
			_hasGoalFeetYaw = false;
			_hasPrevAnmPose = false;
			_hasLastTargetR = false;
			_hasLastTargetL = false;
			_switchBlendActive = false;
			_hasLastSolvedHands = false;
			_hasSwitchStartR = false;
			_hasSwitchStartL = false;
			_hasFractureLh = false;
			_suppressLeftIkForGesture = false;
			_lerpRh = 0f;
			_lerpLh = 0f;
			_moveBlend = 0f;
			_swimMoveBlend = 0f;
			_runBlend = 0f;
			_airBlend = 0f;
			_swimBlend = IsSwimming ? 1f : 0f;
			_crouchBlend = DuckFraction >= 0f ? Math.Clamp( DuckFraction, 0f, 1f ) : (IsCrouching ? 1f : 0f);
			_moveU = 0f;
			_moveV = 0f;
			_locoRate = 1f;
			_lastFastSprint = false;
			_smoothLean = Math.Clamp( LeanAmount, -1.3f, 1.3f );
			_elbowWallHitR = 0f;
			_elbowWallHitL = 0f;
			_pistol1pBlend = 0f;
			GestureSeqName = "";
			KickStartTime = -10f;
			_hitFlinchTime = -10f;
			_recoilAnimTime = -10f;
			_gestureHitstopUntil = -10f;
			_gestureHitstopAccum = 0f;
			_reloadOverlayCycle = 0f;
			_procReloadCycle = 0f;
			_triggerAngle = 0f;
			_hasPrevRootPos = false;
			_proxyVelSmooth = Vector3.Zero;
			_proxyStillTime = 0f;
			ResetBoneLayers();
		}

		Target.UseAnimGraph = false;

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		var curDriverPos = Driver.IsValid() ? Driver.WorldPosition : GameObject.WorldPosition;
		if ( _hasPrevRootPos )
		{
			var disp = curDriverPos - _prevRootPos;
			float dispSq = disp.LengthSquared;
			if ( dispSq < 0.0025f )
			{
				_proxyStillTime += dt;
				float tDecay = 1f - MathF.Exp( -(_proxyStillTime >= 0.08f ? 28f : 14f) * dt );
				_proxyVelSmooth = Vector3.Lerp( _proxyVelSmooth, Vector3.Zero, tDecay );
				if ( _proxyStillTime >= 0.12f || _proxyVelSmooth.LengthSquared < 16f )
					_proxyVelSmooth = Vector3.Zero;
			}
			else
			{
				_proxyStillTime = 0f;
				var instVel = dispSq < 64f * 64f ? (disp / dt) : Vector3.Zero;
				float tFollow = 1f - MathF.Exp( -16f * dt );
				_proxyVelSmooth = Vector3.Lerp( _proxyVelSmooth, instVel, tFollow );
			}
		}
		_prevRootPos = curDriverPos;
		_hasPrevRootPos = true;
		_layerFrame++;

		if ( _useNativeAnm )
		{
			EvaluateNativeAnm( dt );
			var rootRot = Rotation.FromYaw( _goalFeetYaw );
			_lastRootTx = new Transform( curDriverPos, rootRot, 1f );
			Target.WorldPosition = curDriverPos;
			Target.WorldRotation = rootRot;
			Target.WorldScale = Vector3.One;
		}
		else
		{
			float eyeYawFb = ZMath.NormalizeAngle( EyeAngles.yaw );
			if ( !_hasGoalFeetYaw ) { _goalFeetYaw = eyeYawFb; _hasGoalFeetYaw = true; }
			else _goalFeetYaw = ZMath.ApproachAngle( _goalFeetYaw, eyeYawFb, dt * 360f );
			var fbRot = (Driver.IsValid() && Driver.BoneWorldTransforms.Length > 0) ? Driver.WorldRotation : Rotation.FromYaw( _goalFeetYaw );
			_lastRootTx = new Transform( curDriverPos, fbRot, 1f );
			Target.WorldPosition = _lastRootTx.Position;
			Target.WorldRotation = _lastRootTx.Rotation;
			Target.WorldScale = Vector3.One;
		}

		bool shadowProxyReady = EnsureFpShadowProxy( IsLocalViewer && IsFirstPerson && !AmpHead && _canShrinkHead );
		Target.RenderType = shadowProxyReady ? ModelRenderer.ShadowRenderType.Off : ModelRenderer.ShadowRenderType.On;

		UpdateProceduralBoneLayers( dt );
		DecayAndSumBoneLayers( dt, allowDecay: true );
		BuildWorldPose( _lastRootTx );
		// Apply SmoothUnfake SLERP BEFORE Weapons.UpdateWeaponTransform so Neck1/Head1/weapon all rise smoothly together!
		ApplySmoothUnfakeBlend();
		_basePoseReady = true;
	}

	private bool TryGetOldRagdollBoneWorld( SkinnedModelRenderer oldRag, int boneIdx, string boneName, out Transform tx )
	{
		if ( !oldRag.IsValid() || string.IsNullOrEmpty( boneName ) )
		{
			tx = global::Transform.Zero;
			return false;
		}
		// Prefer cached live physics BoneObject transform so stale 1P Head1 SetBoneOverride (scale 0.001) never pollutes SmoothUnfake and zero per-frame GetBoneObject scans run!
		if ( boneIdx >= 0 && boneIdx < _unfakeRagdollBones.Length )
		{
			var bo = _unfakeRagdollBones[boneIdx];
			if ( bo.IsValid() )
			{
				tx = bo.WorldTransform;
				return true;
			}
		}
		if ( ZBoneUtil.TryGetBoneTransform( oldRag, boneName, out tx ) ) return true;
		string norm = NormalizeTpikBoneName( boneName );
		return !ReferenceEquals( norm, boneName ) && ZBoneUtil.TryGetBoneTransform( oldRag, norm, out tx );
	}

	private void ApplySmoothUnfakeBlend()
	{
		if ( !OldRagdollRenderer.IsValid() || OldRagdollRenderer.Model is null || UnfakeStartTime <= 0f ) return;
		float elapsed = Time.Now - UnfakeStartTime;
		if ( elapsed < 0f || elapsed >= 1.0f ) return;

		if ( OldRagdollRenderer.SceneModel is not null )
			OldRagdollRenderer.SceneModel.RenderingEnabled = false;
		float k = Math.Clamp( elapsed / 0.8f, 0f, 1f );
		int vnR = _worldPose.Length;
		if ( _preUnfakePose.Length < vnR || _unfakeFound.Length < vnR ) return;
		if ( _cachedUnfakeRagdoll != OldRagdollRenderer || _unfakeRagdollBones.Length != vnR )
		{
			_cachedUnfakeRagdoll = OldRagdollRenderer;
			_unfakeRagdollBones = new GameObject[vnR];
			for ( int b = 0; b < vnR; b++ )
			{
				string bn = _boneNames[b];
				if ( string.IsNullOrEmpty( bn ) ) continue;
				var bo = ZBoneUtil.GetBoneObject( OldRagdollRenderer, bn );
				if ( !bo.IsValid() )
				{
					string norm = NormalizeTpikBoneName( bn );
					if ( !ReferenceEquals( norm, bn ) ) bo = ZBoneUtil.GetBoneObject( OldRagdollRenderer, norm );
				}
				_unfakeRagdollBones[b] = bo;
			}
		}
		for ( int i = 0; i < vnR; i++ )
			_preUnfakePose[i] = (i < _hasFpHeadUncollapsed.Length && _hasFpHeadUncollapsed[i]) ? _fpHeadUncollapsedWorld[i] : _worldPose[i];
		Array.Clear( _unfakeFound );

		for ( int t = 0; t < vnR; t++ )
		{
			int i = _topoOrder[t];
			int p = _parentIdx[i];
			bool hasParent = p >= 0 && p < vnR && p != i;
			var m2 = _preUnfakePose[i];
			Transform blendedUncollapsed;
			if ( TryGetOldRagdollBoneWorld( OldRagdollRenderer, i, _boneNames[i], out var m1 )
				&& IsValidTx( m1 ) && m1.Position.DistanceSquared( m2.Position ) < 250f * 250f )
			{
				blendedUncollapsed = new Transform(
					Vector3.Lerp( m1.Position, m2.Position, k ),
					Rotation.Slerp( m1.Rotation.Normal, m2.Rotation.Normal, k ).Normal,
					1f );
				_unfakeFound[i] = true;
			}
			else if ( hasParent && _unfakeFound[p] )
			{
				var pPre = _preUnfakePose[p];
				var pCur = (p < _hasFpHeadUncollapsed.Length && _hasFpHeadUncollapsed[p]) ? _fpHeadUncollapsedWorld[p] : _worldPose[p];
				var rel = pPre.WithScale( 1f ).ToLocal( m2.WithScale( 1f ) );
				blendedUncollapsed = pCur.WithScale( 1f ).ToWorld( rel ).WithScale( 1f );
				_unfakeFound[i] = true;
			}
			else
			{
				continue;
			}

			if ( i < _hasFpHeadUncollapsed.Length && _hasFpHeadUncollapsed[i] )
				_fpHeadUncollapsedWorld[i] = blendedUncollapsed;

			float targetScale = _isShrunk[i] ? 0.001f : (i == _spine2V ? BreathScale : 1f);
			// Keep children of shrunk ancestors collapsed cleanly inside parent pivot on the visible 1P body
			if ( hasParent && _worldPose[p].Scale.x < 0.05f )
			{
				var pUncollapsed = (p < _hasFpHeadUncollapsed.Length && _hasFpHeadUncollapsed[p]) ? _fpHeadUncollapsedWorld[p] : _worldPose[p].WithScale( 1f );
				var rel = pUncollapsed.WithScale( 1f ).ToLocal( blendedUncollapsed );
				var collapsed = _worldPose[p].ToWorld( rel );
				collapsed.Scale = targetScale;
				_worldPose[i] = collapsed;
			}
			else
			{
				_worldPose[i] = blendedUncollapsed.WithScale( targetScale );
			}
		}
	}

	/// <summary>Re-evaluates _worldPose immediately when late bone layers (bandage/medkit/walkietalkie) were set after PrepareBasePose.</summary>
	public void FlushDirtyBoneLayers( float dt = 0f )
	{
		if ( !_basePoseReady || !_layersDirtyAfterBase ) return;
		float safeDt = dt > 0f ? Math.Clamp( dt, 0.001f, 0.05f ) : Math.Clamp( Time.Delta, 0.001f, 0.05f );
		_layersDirtyAfterBase = false;
		DecayAndSumBoneLayers( safeDt, allowDecay: false );
		BuildWorldPose( _lastRootTx );
		ApplySmoothUnfakeBlend();
	}

	/// <summary>Phase 2: apply late bone layers, exact 2-bone IK, always-on Ulna/Wrist/Elbow helpers, smooth fingers &amp; push.</summary>
	public void FinalizeIkAndPush()
	{
		if ( !_basePoseReady || !Target.IsValid() ) return;
		var tSm = Target.SceneModel;
		int tBones = tSm?.Model?.BoneCount ?? 0;
		if ( tSm is null || tBones <= 0 ) return;

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );

		// Apply AnimZoom cheek-weld tilt using CURRENT-frame head position & weapon position (sh_anim.lua:191-205)
		if ( IsAiming && DesiredWeaponPos != Vector3.Zero && _headV >= 0 && _headV < _worldPose.Length )
		{
			float dot = Vector3.Dot( (DesiredWeaponPos - _worldPose[_headV].Position).Normal, EyeAngles.ToRotation().Right );
			float p = Math.Clamp( -dot * 50f, -20f, 20f );
			if ( MathF.Abs( p ) > 0.01f )
				SetBoneLayer( "head", Vector3.Zero, new Angles( p, 0f, 0f ), "aiming", 0.1f, dt );
		}

		// Re-run base FK (+ SmoothUnfake if active) if buttstockattack / holding / aiming / bandage added bone layers after PrepareBasePose
		FlushDirtyBoneLayers( dt );

		_triggerAngle = ZMath.LerpFT( IsFiring ? 1f : 0.1f, _triggerAngle, (IsFiring && IsFirearm && !IsReloading) ? 30f : 0f, dt );

		bool wantR = RightIkEnabled && !AmpRArm && IsValidTx( RightHandWorld );
		bool wantL = LeftIkEnabled && !AmpLArm && !_suppressLeftIkForGesture && IsValidTx( LeftHandWorld );
		// Cache last targets in character-root-local space so holster/lower-fists/ZManip fade-out tracks a running player smoothly!
		if ( wantR ) { _lastTargetR = _lastRootTx.ToLocal( RightHandWorld.WithScale( 1f ) ); _hasLastTargetR = true; }
		if ( wantL ) { _lastTargetL = _lastRootTx.ToLocal( LeftHandWorld.WithScale( 1f ) ); _hasLastTargetL = true; }
		var fallbackR = _rHandV >= 0 && _rHandV < _worldPose.Length ? _worldPose[_rHandV].WithScale( 1f ) : _lastRootTx;
		var fallbackL = _lHandV >= 0 && _lHandV < _worldPose.Length ? _worldPose[_lHandV].WithScale( 1f ) : _lastRootTx;
		var targetR = wantR ? RightHandWorld.WithScale( 1f ) : (_hasLastTargetR ? _lastRootTx.ToWorld( _lastTargetR ).WithScale( 1f ) : fallbackR);
		var targetL = wantL ? LeftHandWorld.WithScale( 1f ) : (_hasLastTargetL ? _lastRootTx.ToWorld( _lastTargetL ).WithScale( 1f ) : fallbackL);
		bool hasStandardTargetR = wantR || _hasLastTargetR;
		bool hasStandardTargetL = wantL || _hasLastTargetL;

		// Handcuffed front-waist override (weapon_hands_sh.lua:316-335: shared waist center, ±3.5 HU left/right along pelvis Forward)
		if ( Handcuffed && _pelvisV >= 0 && _pelvisV < _worldPose.Length )
		{
			_cuffedCrouchLerp = ZMath.LerpFT( 0.24f, _cuffedCrouchLerp, IsCrouching ? 1f : 0f, dt );
			float c = _cuffedCrouchLerp;
			var pel = _worldPose[_pelvisV].WithScale( 1f );
			var pr = pel.Rotation;
			var cuffCenter = pel.Position + pr.Up * (6f + 12f * c) + pr.Right * (2f - 14f * c) + pr.Forward * (4f * c);
			var waistRot = Rotation.LookAt( SafeDir( pr.Up, Vector3.Forward ), Vector3.Up );
			var posL = cuffCenter + waistRot.Left * 3.5f;
			var posR = cuffCenter + waistRot.Right * 3.5f;
			targetR = new Transform( posR, (waistRot * new Angles( 90f - 50f * c, -15f, 180f ).ToRotation()).Normal );
			targetL = new Transform( posL, (waistRot * new Angles( 90f - 50f * c, 15f, 0f ).ToRotation()).Normal );
			wantR = !AmpRArm;
			wantL = !AmpLArm;
			hasStandardTargetR = true;
			hasStandardTargetL = true;
		}

		// Left-arm fracture dangle drift (exact cl_tpik.lua:1182-1187, 1243-1247: world -Vector3.Up gravity + frame-rate-independent wandering sag)
		if ( wantL && IsFirearm && !IsReloading && LArmFracture > 0.99f && !Handcuffed )
		{
			var erF = EyeAngles.ToRotation();
			var drift = (-Vector3.Up * 0.6f + erF.Forward * 0.4f + (IsTwoHandedFirearm ? erF.Right * 0.7f : Vector3.Zero) + Velocity / 400f) * 0.5f;
			if ( !_hasFractureLh || _lastFractureLh.DistanceSquared( targetL.Position ) > 64f * 64f )
			{
				_lastFractureLh = targetL.Position;
				_lastFractureLhRot = targetL.Rotation;
				_hasFractureLh = true;
			}
			float fAlpha = ZMath.LerpFrameTime2( IsTwoHandedFirearm ? 0.05f : 0.01f, dt );
			_lastFractureLh = Vector3.Lerp( _lastFractureLh + drift * (dt * 66f), targetL.Position, fAlpha );
			_lastFractureLhRot = Rotation.Slerp( _lastFractureLhRot, (targetL.Rotation * Rotation.FromAxis( Vector3.Forward, 95f )).Normal, ZMath.LerpFrameTime2( 0.5f, dt ) );
			targetL = new Transform( _lastFractureLh, _lastFractureLhRot );
		}
		else _hasFractureLh = false;

		// Exact blend weights: Approach at 2.0/s -> InOutSine (cl_tpik.lua:966-967)
		_lerpRh = ZMath.Approach( _lerpRh, wantR ? 1f : 0f, dt * 2.0f );
		_lerpLh = ZMath.Approach( _lerpLh, wantL ? 1f : 0f, dt * 2.0f );
		if ( _lerpRh <= 0.001f ) _hasLastTargetR = false;
		if ( _lerpLh <= 0.001f ) _hasLastTargetL = false;
		float wR = ZMath.InOutSine( _lerpRh );
		float wL = ZMath.InOutSine( _lerpLh );
		// During early SmoothUnfake stand-up (when not ADS), ramp TPIK arms smoothly off the rising ragdoll blend instead of popping stiffly
		if ( !IsAiming && OldRagdollRenderer.IsValid() && UnfakeStartTime > 0f )
		{
			float ufElapsed = Time.Now - UnfakeStartTime;
			if ( ufElapsed >= 0f && ufElapsed < 0.8f )
			{
				float ufGate = ZMath.InOutSine( Math.Clamp( (ufElapsed - 0.10f) / 0.35f, 0f, 1f ) );
				wR *= ufGate;
				wL *= ufGate;
			}
		}

		var eyeHalf = new Angles( ZMath.NormalizeAngle( EyeAngles.pitch ) * 0.5f, EyeAngles.yaw, EyeAngles.roll );
		var er = eyeHalf.ToRotation();
		var eyeFull = EyeAngles.ToRotation();
		Vector3 headPos = _headV >= 0 && _headV < _worldPose.Length ? _worldPose[_headV].Position : (WorldPosition + Vector3.Up * 62f);

		// Smooth 1P pistol sightline clearance: drop elbows naturally below the sight axis and solve the
		// UpperArm->Forearm IK chain to a slightly tucked forearm-end target while keeping Hand + fingers
		// locked to the exact pistol grip. Because SceneAnimationSystem evaluates Source 1 $proceduralbones
		// (STUDIO_PROC_QUATINTERP on Ulna/Wrist) relative to Forearm, shifting Forearm's solved end automatically
		// moves the bulky jacket sleeve cuff cleanly below the rear iron sights on BOTH procedural and
		// non-procedural models, while leaving rifles/shotguns/SMGs, fists/melee, reloads, handcuffs, 3P/bots,
		// and the 1P shadow proxy untouched.
		bool is1pPistolReady = IsFirstPerson && IsFirearm && !IsTwoHandedFirearm && !IsReloading && !Handcuffed;
		bool is1pPistolAds = is1pPistolReady && (IsAiming || (IsLocalViewer && ZWeaponController.DebugForceAds));
		float targetPistolClear = is1pPistolAds ? 1f : (is1pPistolReady ? 0.35f : 0f);
		_pistol1pBlend = ZMath.LerpFT( 0.18f, _pistol1pBlend, targetPistolClear, dt );
		float pClearR = _pistol1pBlend * wR;
		float pClearL = _pistol1pBlend * wL;
		Vector3 foreOffR = pClearR > 0.001f ? (-eyeFull.Forward * 2.0f - eyeFull.Up * 2.0f + eyeFull.Right * 0.5f) * pClearR : Vector3.Zero;
		Vector3 foreOffL = pClearL > 0.001f ? (-eyeFull.Forward * 1.6f - eyeFull.Up * 1.5f - eyeFull.Right * 0.5f) * pClearL : Vector3.Zero;

		float swEase = 1f;
		if ( _switchBlendActive )
		{
			float swT = Math.Clamp( (Time.Now - _switchBlendStart) / MathF.Max( _switchBlendDur, 0.05f ), 0f, 1f );
			if ( swT >= 1f ) _switchBlendActive = false;
			else swEase = ZMath.InOutSine( swT );
		}

		if ( wR > 0.001f && _rUpperV >= 0 && _rForeV >= 0 && _rHandV >= 0 )
		{
			var tR = targetR.WithScale( 1f );
			if ( _useAnmRotDelta && hasStandardTargetR && _rHandV < _anmBoneDelta.Length )
				tR.Rotation = (tR.Rotation * _anmBoneDelta[_rHandV]).Normal;
			var blendR = global::Transform.Lerp( _worldPose[_rHandV].WithScale( 1f ), tR, wR, true );
			if ( _switchBlendActive && _hasSwitchStartR )
				blendR = global::Transform.Lerp( _lastRootTx.ToWorld( _switchStartR ).WithScale( 1f ), blendR, swEase, true );
			var poleR = headPos + er.Right * MathX.Lerp( 25f, 32f, pClearR ) - er.Up * MathX.Lerp( 20f, 44f, pClearR ) - er.Forward * MathX.Lerp( 20f, 14f, pClearR );
			poleR = AvoidElbowWall( _worldPose[_rUpperV].Position, poleR, ref _elbowWallHitR, ref _elbowWallNormR, dt );
			SolveTwoBoneArm( _rUpperV, _rForeV, _rHandV, blendR, poleR, _rUpperLen, _rForeLen, er, isRight: true, foreOffR );
			PropagateChildren( _rUpperV, _rForeV, _rHandV, _rUlnaV, _rWristV, _rElbowV );
		}
		if ( wL > 0.001f && _lUpperV >= 0 && _lForeV >= 0 && _lHandV >= 0 )
		{
			var tL = targetL.WithScale( 1f );
			if ( _useAnmRotDelta && hasStandardTargetL && _lHandV < _anmBoneDelta.Length )
				tL.Rotation = (tL.Rotation * _anmBoneDelta[_lHandV]).Normal;
			var blendL = global::Transform.Lerp( _worldPose[_lHandV].WithScale( 1f ), tL, wL, true );
			if ( _switchBlendActive && _hasSwitchStartL )
				blendL = global::Transform.Lerp( _lastRootTx.ToWorld( _switchStartL ).WithScale( 1f ), blendL, swEase, true );
			// Exact shared.lua:2284-2287: IsFemale (+0.2) / StupidGun (+0.3) offset applies ONLY on firearm WorldModelFake along roll-free aim Right!
			bool isFakeFirearm = IsFirearm && (IsExactFake || (WeaponFingerSource.IsValid() && WeaponLiveWorldBones is not null));
			if ( isFakeFirearm && (IsFemale || StupidGun) )
			{
				var aimRight = new Angles( EyeAngles.pitch, EyeAngles.yaw, 0f ).ToRotation().Right;
				if ( IsFemale ) blendL.Position += aimRight * 0.2f * wL;
				if ( StupidGun ) blendL.Position += aimRight * 0.3f * wL;
			}
			var poleL = headPos - er.Right * MathX.Lerp( 25f, 32f, pClearL ) - er.Up * MathX.Lerp( 20f, 44f, pClearL ) - er.Forward * (8f * pClearL);
			poleL = AvoidElbowWall( _worldPose[_lUpperV].Position, poleL, ref _elbowWallHitL, ref _elbowWallNormL, dt );
			SolveTwoBoneArm( _lUpperV, _lForeV, _lHandV, blendL, poleL, _lUpperLen, _lForeLen, er, isRight: false, foreOffL );
			PropagateChildren( _lUpperV, _lForeV, _lHandV, _lUlnaV, _lWristV, _lElbowV );
		}

		// Copy live animated fingers IN HAND-LOCAL / PARENT-LOCAL SPACE smoothly blended by wL / wR so fingers never pop on IK fade!
		if ( !Handcuffed )
		{
			bool doL = wL > 0.001f && _lHandV >= 0;
			bool doR = wR > 0.001f && _rHandV >= 0;
			bool wantSrcL = doL && string.IsNullOrEmpty( HoldPoseL );
			bool wantSrcR = doR && string.IsNullOrEmpty( HoldPoseR );

			bool hasLeftBank = wantSrcL && _leftFingerBank is not null && _leftFingerBankPos is not null && _leftFingerBankRot is not null;
			bool srcL = wantSrcL && !hasLeftBank;
			if ( WeaponFingerSource.IsValid() && WeaponFingerSource.Model is not null && (wantSrcR || srcL) )
				CopyFingersFromWeapon( WeaponFingerSource, WeaponLiveWorldBones, srcL, wantSrcR, wL, wR );
			else if ( _fingerBank is not null && _fingerBankPos is not null && _fingerBankRot is not null && (wantSrcR || srcL) )
				CopyFingersFromBank( _fingerBank, _fingerBankPos, _fingerBankRot, srcL, wantSrcR, wL, wR );

			if ( hasLeftBank )
				CopyFingersFromBank( _leftFingerBank, _leftFingerBankPos, _leftFingerBankRot, copyL: true, copyR: false, wL, 0f, useLeftCache: true );

			if ( doL && !string.IsNullOrEmpty( HoldPoseL ) )
				ApplyNamedHandPose( HoldPoseL, isLeft: true, wL );
			if ( doR && !string.IsNullOrEmpty( HoldPoseR ) )
				ApplyNamedHandPose( HoldPoseR, isLeft: false, wR );
		}

		// Trigger finger curl inward (exact shared.lua:2224-2225: pitch = 0.3 * trigger, negative local yaw in ValveBiped) strictly on firearms outside reload
		if ( IsFirearm && !IsReloading && !Handcuffed && wR > 0.001f && _rFinger12V >= 0 && _triggerAngle > 0.01f && !_isShrunk[_rFinger12V] )
		{
			float trig = _triggerAngle * wR;
			var f = _worldPose[_rFinger12V];
			f.Rotation = (f.Rotation * new Angles( trig * 0.3f, -trig, 0f ).ToRotation()).Normal;
			_worldPose[_rFinger12V] = f;
			PropagateChildren( _rFinger12V );
		}

		if ( _switchBlendActive && _switchStartFingerLocal.Length == _worldPose.Length )
		{
			if ( _switchCurFingerLocal.Length != _worldPose.Length )
				_switchCurFingerLocal = new Transform[_worldPose.Length];
			// Pass 1: snapshot current parent-local finger transforms so Pass 2 preserves CopyFingersFromWeapon phalanges
			for ( int i = 0; i < _worldPose.Length; i++ )
			{
				if ( i >= _isFingerBone.Length || _isFingerBone[i] == 0 ) continue;
				int p = _parentIdx[i];
				if ( p < 0 || p >= _worldPose.Length ) continue;
				_switchCurFingerLocal[i] = _worldPose[p].WithScale( 1f ).ToLocal( _worldPose[i].WithScale( 1f ) );
			}
			// Pass 2: rebuild parent -> child in _topoOrder with slerped rotations and parent-collapse awareness
			for ( int t = 0; t < _topoOrder.Length; t++ )
			{
				int i = _topoOrder[t];
				if ( i < 0 || i >= _isFingerBone.Length || _isFingerBone[i] == 0 ) continue;
				int p = _parentIdx[i];
				if ( p < 0 || p >= _worldPose.Length ) continue;
				bool collapseToParent = _worldPose[p].Scale.x < 0.05f;
				var pTx = collapseToParent ? _worldPose[p] : _worldPose[p].WithScale( 1f );
				var curLocal = _switchCurFingerLocal[i];
				var blendedRot = Rotation.Slerp( _switchStartFingerLocal[i], curLocal.Rotation.Normal, swEase ).Normal;
				var localTx = new Transform( curLocal.Position, blendedRot, 1f );
				var wp = pTx.ToWorld( localTx );
				wp.Scale = _isShrunk[i] ? 0.001f : _worldPose[i].Scale.x;
				_worldPose[i] = wp;
			}
		}

		// Always-on procedural Ulna/Wrist forearm twist & Elbow halfway bend for BOTH IK and non-IK arms
		// (m_anm.zanim / f_anm.zanim omit Source 1 $proceduralbones, so computing them every frame eliminates pinched cuffs everywhere!)
		ApplyArmHelperBones( _rUpperV, _rForeV, _rHandV, _rUlnaV, _rWristV, _rElbowV, _bindHandToForeR, _bindUpperToForeR, _bindForeToUlnaR, _bindForeToWristR, _bindUpperToElbowR, _rForeLen, useForeAxisEnd: foreOffR.LengthSquared > 1e-6f );
		ApplyArmHelperBones( _lUpperV, _lForeV, _lHandV, _lUlnaV, _lWristV, _lElbowV, _bindHandToForeL, _bindUpperToForeL, _bindForeToUlnaL, _bindForeToWristL, _bindUpperToElbowL, _lForeLen, useForeAxisEnd: foreOffL.LengthSquared > 1e-6f );

		if ( _rHandV >= 0 && _rHandV < _worldPose.Length && IsValidTx( _worldPose[_rHandV] ) )
		{
			_lastSolvedR = _lastRootTx.ToLocal( _worldPose[_rHandV].WithScale( 1f ) );
			_hasLastSolvedHands = true;
		}
		if ( _lHandV >= 0 && _lHandV < _worldPose.Length && IsValidTx( _worldPose[_lHandV] ) )
			_lastSolvedL = _lastRootTx.ToLocal( _worldPose[_lHandV].WithScale( 1f ) );

		// Push final poses via persistent SetBoneOverride BEFORE SceneAnimationSystem runs at Stage.UpdateBones(0).
		// Never call SceneModel.Update(0) manually (causes GPU DMA page fault on Vulkan).
		var rootTx = Target.WorldTransform;
		var shadowSm = (_fpShadowGo.IsValid() && _fpShadowGo.Enabled && _fpShadowSmr.IsValid()) ? _fpShadowSmr.SceneModel : null;
		int shadowBones = shadowSm?.Model?.BoneCount ?? 0;
		if ( shadowSm is not null )
			_fpShadowSmr.WorldTransform = rootTx;

		int vn = Math.Min( _worldPose.Length, tBones );
		for ( int i = 0; i < vn; i++ )
		{
			var wp = _worldPose[i];
			var localTx = rootTx.ToLocal( wp );
			if ( !IsFiniteVec( localTx.Position ) || !IsValidRot( localTx.Rotation ) )
				localTx = i < _bindModelSpace.Length ? _bindModelSpace[i] : global::Transform.Zero.WithScale( 1f );
			else
				localTx.Rotation = localTx.Rotation.Normal;
			float sc = float.IsFinite( wp.Scale.x ) ? Math.Clamp( wp.Scale.x, 0.0001f, 4f ) : 1f;
			localTx.Scale = sc;
			tSm.SetBoneOverride( i, in localTx );

			if ( shadowSm is not null && i < shadowBones )
			{
				Transform shTx;
				if ( i < _hasFpHeadUncollapsed.Length && _hasFpHeadUncollapsed[i] )
				{
					shTx = rootTx.ToLocal( _fpHeadUncollapsedWorld[i] );
					if ( !IsFiniteVec( shTx.Position ) || !IsValidRot( shTx.Rotation ) )
						shTx = localTx;
					else
						shTx.Rotation = shTx.Rotation.Normal;
				}
				else
				{
					shTx = localTx;
				}
				float bSc = float.IsFinite( BreathScale ) ? Math.Clamp( BreathScale, 0.5f, 1.5f ) : 1f;
				shTx.Scale = _isAmpShrunk[i] ? 0.001f : (i == _spine2V ? bSc : 1f);
				shadowSm.SetBoneOverride( i, in shTx );
			}
		}

		// Sync bonemerged overlays (3D bandages, team armband, armor, hats, gas mask) using cached child SkinnedModelRenderers (eliminates per-frame GetComponent scans!)
		int curTargetChildren = Target.GameObject.Children.Count;
		if ( curTargetChildren != _cachedBmChildCount || Time.Now >= _nextBmRefreshTime )
		{
			_cachedBmChildCount = curTargetChildren;
			_nextBmRefreshTime = Time.Now + 0.25f;
			_cachedBmChildren.Clear();
			foreach ( var ch in Target.GameObject.Children )
			{
				if ( !ch.IsValid() ) continue;
				var bmComp = ch.GetComponent<SkinnedModelRenderer>( true );
				if ( bmComp.IsValid() && bmComp.BoneMergeTarget == Target )
					_cachedBmChildren.Add( bmComp );
			}
		}
		for ( int ci = 0; ci < _cachedBmChildren.Count; ci++ )
		{
			var bm = _cachedBmChildren[ci];
			if ( !bm.IsValid() || !bm.GameObject.IsValid() || !bm.GameObject.Enabled || bm.BoneMergeTarget != Target ) continue;
			int bmBones = bm.SceneModel?.Model?.BoneCount ?? 0;
			if ( bmBones > 0 && bm.Model is not null )
			{
				var layout = GetBoneMergeLayout( bm.Model );
				if ( layout is null ) continue;
				if ( _bmWorldTmp.Length < bmBones )
				{
					_bmWorldTmp = new Transform[bmBones];
					_bmPlacedTmp = new bool[bmBones];
				}
				Array.Clear( _bmPlacedTmp, 0, bmBones );

				bool shadowsOnly = bm.RenderType == ModelRenderer.ShadowRenderType.ShadowsOnly;
				var bmRoot = bm.WorldTransform;
				for ( int ti = 0; ti < layout.Topo.Length; ti++ )
				{
					int bi = layout.Topo[ti];
					if ( bi < 0 || bi >= bmBones ) continue;
					string bName = layout.Names[bi];
					Transform wt;
					if ( !string.IsNullOrEmpty( bName ) && _nameToIdx.TryGetValue( bName, out int vi ) && vi < _worldPose.Length )
					{
						wt = _worldPose[vi];
						// Preserve full-size uncollapsed head transform on ShadowsOnly headgear (helmets/masks/hats) in 1P so their shadows stay intact
						if ( shadowsOnly && vi < _hasFpHeadUncollapsed.Length && _hasFpHeadUncollapsed[vi] )
							wt = _fpHeadUncollapsedWorld[vi].WithScale( 1f );
						else if ( shadowsOnly && _isFpHeadHidden[vi] && !_isAmpShrunk[vi] )
							wt = wt.WithScale( 1f );
						else if ( !shadowsOnly && (_isFpHeadHidden[vi] || _isAmpShrunk[vi]) )
							wt = wt.WithScale( 0.001f );
						_bmWorldTmp[bi] = wt;
						_bmPlacedTmp[bi] = true;
					}
					else
					{
						int bp = layout.Parent[bi];
						if ( bp < 0 || bp >= bmBones || !_bmPlacedTmp[bp] ) continue;
						var pWt = _bmWorldTmp[bp];
						bool pCollapsed = pWt.Scale.x < 0.05f;
						float bmSc = float.IsFinite( bmRoot.Scale.x ) && bmRoot.Scale.x > 0.01f ? bmRoot.Scale.x : 1f;
						wt = pCollapsed
							? pWt.ToWorld( layout.BindLocal[bi] )
							: pWt.WithScale( bmSc ).ToWorld( layout.BindLocal[bi] );
						wt.Scale = pCollapsed ? 0.001f : 1f;
						_bmWorldTmp[bi] = wt;
						_bmPlacedTmp[bi] = true;
					}
					var bmLocal = bmRoot.ToLocal( wt );
					if ( !IsFiniteVec( bmLocal.Position ) || !IsValidRot( bmLocal.Rotation ) ) continue;
					bmLocal.Rotation = bmLocal.Rotation.Normal;
					bmLocal.Scale = float.IsFinite( wt.Scale.x ) ? Math.Clamp( wt.Scale.x, 0.0001f, 4f ) : 1f;
					bm.SceneModel.SetBoneOverride( bi, in bmLocal );
				}
			}
		}

		WeaponLiveWorldBones = null;
		_fingerBank = null;
		_fingerBankPos = null;
		_fingerBankRot = null;
		_leftFingerBank = null;
		_leftFingerBankPos = null;
		_leftFingerBankRot = null;
	}

	public void ApplyNow()
	{
		PrepareBasePose();
		FinalizeIkAndPush();
	}

	private static bool IsFiniteVec( Vector3 v )
		=> float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

	private static bool IsValidRot( Rotation r )
	{
		float l2 = r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w;
		return float.IsFinite( l2 ) && l2 > 1e-6f;
	}

	private static bool IsValidTx( Transform tx )
		=> IsFiniteVec( tx.Position ) && IsValidRot( tx.Rotation );

	private static Vector3 SafeDir( Vector3 delta, Vector3 fallback )
	{
		float lenSq = delta.LengthSquared;
		return (float.IsFinite( lenSq ) && lenSq > 1e-6f) ? (delta / MathF.Sqrt( lenSq )) : fallback;
	}

	private Vector3 AvoidElbowWall( Vector3 shoulder, Vector3 pole, ref float hitLerp, ref Vector3 hitNorm, float dt )
	{
		if ( !Scene.IsValid() ) return pole;
		var tr = Scene.Trace.Ray( shoulder, pole ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
		hitLerp = ZMath.LerpFT( 0.1f, hitLerp, tr.Hit ? (1f - tr.Fraction) : 0f, dt );
		if ( tr.Hit )
		{
			var lerped = ZMath.LerpVectorFT( 0.1f, hitNorm, tr.Normal, dt );
			hitNorm = lerped.LengthSquared > 1e-4f ? lerped.Normal : tr.Normal;
		}
		if ( hitLerp > 0.01f )
		{
			float dot = Math.Clamp( Vector3.Dot( hitNorm, SafeDir( pole - shoulder, Vector3.Forward ) ), -1f, 1f );
			float sinA = MathF.Sqrt( MathF.Max( 0f, 1f - dot * dot ) );
			pole += hitNorm * (20f * hitLerp * sinA);
		}
		return pole;
	}

	/// <summary>
	/// Exact analytical 2-bone arm IK (Law of Cosines) with exact ValveBiped hinge basis (+X along limb, +Z = Cross(chord, pole)).
	/// Zero shoulder detachment in close ADS/fists, zero hand error when reachable, zero Euler gimbal lock, zero elbow twist error.
	/// </summary>
	private void SolveTwoBoneArm( int iUpper, int iMid, int iEnd, Transform targetHand, Vector3 polePos, float upperLen, float foreLen, Rotation eyeRot, bool isRight, Vector3 forearmEndOffset = default )
	{
		Vector3 s0 = _worldPose[iUpper].Position;
		Vector3 handAnchor = targetHand.Position;
		bool hasForeOffset = forearmEndOffset.LengthSquared > 1e-6f;
		Vector3 endAnchor = handAnchor;
		if ( hasForeOffset )
		{
			float rawDist = handAnchor.Distance( s0 );
			float minSafe = MathF.Abs( upperLen - foreLen ) + 4f;
			float safety = Math.Clamp( (rawDist - minSafe) / 4f, 0f, 1f );
			endAnchor = handAnchor + forearmEndOffset * safety;
		}
		Vector3 toEnd = endAnchor - s0;
		float dist = toEnd.Length;
		var fbChord = isRight ? eyeRot.Right : eyeRot.Left;
		Vector3 chord = SafeDir( toEnd, fbChord );

		// Project elbow pole onto plane perpendicular to shoulder->hand chord
		Vector3 toPole = polePos - s0;
		Vector3 polePerp = toPole - chord * Vector3.Dot( toPole, chord );
		if ( polePerp.LengthSquared < 1e-4f )
		{
			var fb1 = -eyeRot.Up + (isRight ? eyeRot.Right : eyeRot.Left) * 0.5f;
			polePerp = fb1 - chord * Vector3.Dot( fb1, chord );
			if ( polePerp.LengthSquared < 1e-4f )
			{
				var fb2 = isRight ? Vector3.Right : Vector3.Left;
				polePerp = fb2 - chord * Vector3.Dot( fb2, chord );
			}
		}
		Vector3 poleDir = SafeDir( polePerp, -Vector3.Up );

		float maxReach = upperLen + foreLen - 1e-3f;
		float minReach = MathF.Abs( upperLen - foreLen ) + 0.25f;
		Vector3 s1, s2;
		if ( dist >= maxReach )
		{
			s1 = s0 + chord * upperLen;
			s2 = s1 + chord * foreLen;
		}
		else
		{
			float d = MathF.Max( dist, minReach );
			float cosA = Math.Clamp( (upperLen * upperLen + d * d - foreLen * foreLen) / (2f * upperLen * d), -1f, 1f );
			float sinA = MathF.Sqrt( MathF.Max( 0f, 1f - cosA * cosA ) );
			s1 = s0 + chord * (upperLen * cosA) + poleDir * (upperLen * sinA);
			if ( dist >= minReach )
			{
				s2 = endAnchor;
			}
			else
			{
				var fDirMin = SafeDir( endAnchor - s1, -poleDir );
				s2 = s1 + fDirMin * foreLen;
			}
		}

		Vector3 uDir = SafeDir( s1 - s0, poleDir );
		Vector3 fDir = SafeDir( s2 - s1, chord );
		// Exact ValveBiped elbow hinge axis: +Z = Cross(chord, poleDir) == Cross(fDir, uDir) on both L and R arms (continuous even when straight!)
		Vector3 zAxis = SafeDir( Vector3.Cross( chord, poleDir ), Vector3.Up );
		var rotU = Rotation.LookAt( uDir, zAxis ).Normal;
		var rotF = Rotation.LookAt( fDir, zAxis ).Normal;
		if ( _useAnmRotDelta )
		{
			if ( iUpper < _anmBoneDelta.Length ) rotU = (rotU * _anmBoneDelta[iUpper]).Normal;
			if ( iMid < _anmBoneDelta.Length ) rotF = (rotF * _anmBoneDelta[iMid]).Normal;
		}
		var rotH = IsValidRot( targetHand.Rotation ) ? targetHand.Rotation.Normal : rotF;

		Vector3 finalHandPos = s2;
		if ( hasForeOffset )
		{
			Vector3 toHand = handAnchor - s0;
			float hDist = toHand.Length;
			finalHandPos = hDist > maxReach ? (s0 + SafeDir( toHand, chord ) * maxReach) : handAnchor;
		}

		_worldPose[iUpper] = new Transform( s0, rotU, 1f );
		_worldPose[iMid] = new Transform( s1, rotF, 1f );
		_worldPose[iEnd] = new Transform( finalHandPos, rotH, 1f );
	}

	private void ApplyArmHelperBones( int iUpper, int iMid, int iEnd, int iUlna, int iWrist, int iElbow,
		Rotation bindHandToFore, Rotation bindUpperToFore, Transform bindForeToUlna, Transform bindForeToWrist, Transform bindUpperToElbow, float foreLen, bool useForeAxisEnd = false )
	{
		if ( iMid < 0 || iEnd < 0 || iMid >= _worldPose.Length || iEnd >= _worldPose.Length || _isShrunk[iMid] ) return;
		var foreTx = _worldPose[iMid];
		var handTx = _worldPose[iEnd];
		var s1 = foreTx.Position;
		var rotF = IsValidRot( foreTx.Rotation ) ? foreTx.Rotation.Normal : Rotation.Identity;
		var rotH = IsValidRot( handTx.Rotation ) ? handTx.Rotation.Normal : rotF;
		var s2 = useForeAxisEnd ? (s1 + rotF.Forward * foreLen) : handTx.Position;

		if ( iElbow >= 0 && iElbow < _worldPose.Length && !_isShrunk[iElbow] && iUpper >= 0 && iUpper < _worldPose.Length )
		{
			var rotU = IsValidRot( _worldPose[iUpper].Rotation ) ? _worldPose[iUpper].Rotation.Normal : rotF;
			var bendDelta = (bindUpperToFore.Inverse * (rotU.Inverse * rotF)).Normal;
			var halfBend = Rotation.Slerp( Rotation.Identity, bendDelta, 0.5f );
			var elbowRot = (rotU * halfBend * bindUpperToElbow.Rotation).Normal;
			_worldPose[iElbow] = new Transform( s1, elbowRot, 1f );
		}

		if ( iUlna >= 0 || iWrist >= 0 )
		{
			var desiredForeRot = (rotH * bindHandToFore).Normal;
			var qRel = (rotF.Inverse * desiredForeRot).Normal;
			float twistRad = 2f * MathF.Atan2( qRel.x, qRel.w );
			float twistDeg = Math.Clamp( ZMath.NormalizeAngle( twistRad * (180f / MathF.PI) ), -135f, 135f );
			float safeLen = MathF.Max( foreLen, 1f );
			if ( iUlna >= 0 && iUlna < _worldPose.Length && !_isShrunk[iUlna] )
			{
				float uFrac = Math.Clamp( bindForeToUlna.Position.x / safeLen, 0.1f, 0.9f );
				var uPos = Vector3.Lerp( s1, s2, uFrac );
				var uRot = (rotF * Rotation.FromAxis( Vector3.Forward, twistDeg * 0.5f ) * bindForeToUlna.Rotation).Normal;
				_worldPose[iUlna] = new Transform( uPos, uRot, 1f );
			}
			if ( iWrist >= 0 && iWrist < _worldPose.Length && !_isShrunk[iWrist] )
			{
				float wFrac = Math.Clamp( bindForeToWrist.Position.x / safeLen, 0.5f, 1.0f );
				var wPos = Vector3.Lerp( s1, s2, wFrac );
				var wRot = (rotF * Rotation.FromAxis( Vector3.Forward, twistDeg * 0.92f ) * bindForeToWrist.Rotation).Normal;
				_worldPose[iWrist] = new Transform( wPos, wRot, 1f );
			}
		}
	}

	private void PropagateChildren( int rootIdx, int skipA = -1, int skipB = -1, int skipC = -1, int skipD = -1, int skipE = -1 )
	{
		int vn = _bindLocal.Length;
		for ( int t = 0; t < vn; t++ )
		{
			int i = _topoOrder[t];
			if ( i == rootIdx || i == skipA || i == skipB || i == skipC || i == skipD || i == skipE ) continue;
			if ( _parentIdx[i] == rootIdx || IsDescendantOf( i, rootIdx ) )
			{
				int p = _parentIdx[i];
				if ( p < 0 || p >= vn ) continue;
				bool collapseToParent = _worldPose[p].Scale.x < 0.05f;
				var pTx = collapseToParent ? _worldPose[p] : _worldPose[p].WithScale( 1f );
				var local = _bindLocal[i];
				int fg = _isFingerBone[i];
				if ( fg != 0 )
				{
					bool isLeft = fg is 1 or 4 or 6 or 8 or 10;
					bool curled = isLeft ? CurlGripL : CurlGripR;
					if ( curled )
						local = ApplyProceduralFingerCurl( local, fg );
					else if ( _useNativeAnm && i < _valveToAnm.Length && _valveToAnm[i] >= 0 && _valveToAnm[i] < _anmRot.Length )
					{
						var fRot = (_useAnmRotDelta && i < _anmBoneDelta.Length)
							? (_anmParentDeltaInv[i] * _anmRot[_valveToAnm[i]] * _anmBoneDelta[i]).Normal
							: _anmRot[_valveToAnm[i]];
						local = new Transform( local.Position, fRot, 1f );
					}
				}
				var tx = pTx.ToWorld( local );
				tx.Scale = _isShrunk[i] ? 0.001f : 1f;
				_worldPose[i] = tx;
			}
		}
	}

	private Transform ApplyProceduralFingerCurl( Transform local, int fg )
	{
		bool isLeft = fg is 1 or 4 or 6 or 8 or 10;
		if ( (isLeft && !CurlGripL) || (!isLeft && !CurlGripR) ) return local;
		// Authentic ValveBiped clenched-fist deltas calibrated from c_arms_animations.zanim (fists_idle_01)
		Angles delta = fg switch
		{
			4 => new Angles( 8f, 30f, 21f ),     // L_Finger0 (thumb base)
			5 => new Angles( -23f, 35f, -24f ),  // R_Finger0 (thumb base)
			6 => new Angles( 0f, -6f, -12f ),    // L_Finger01
			7 => new Angles( 0f, 8f, -4f ),      // R_Finger01
			8 => new Angles( -5f, 44f, 8f ),     // L_Finger02
			9 => new Angles( 3f, 45f, -18f ),    // R_Finger02
			1 => new Angles( 0f, -62f, 0f ),     // L_Finger1..4 base
			2 => new Angles( 0f, -62f, 0f ),     // R_Finger1..4 base
			3 => IsFirearm ? new Angles( 0f, -20f, 0f ) : new Angles( 0f, -72f, 0f ), // R_Finger12
			10 => new Angles( 0f, -72f, 0f ),    // L_Finger*1/*2
			_ => new Angles( 0f, -72f, 0f )      // R_Finger*1/*2
		};
		return local.WithRotation( (local.Rotation * delta.ToRotation()).Normal );
	}

	private bool IsDescendantOf( int idx, int ancestor )
	{
		int cur = _parentIdx[idx];
		int guard = 0;
		while ( cur >= 0 && guard++ < 32 )
		{
			if ( cur == ancestor ) return true;
			cur = _parentIdx[cur];
		}
		return false;
	}

	private void BlendFingerTargets( int handIdx, bool isLeft, float weight )
	{
		int vn = _bindLocal.Length;
		if ( handIdx < 0 || handIdx >= vn || _fingerCurWorld.Length < vn || _fingerTgtWorld.Length < vn || _fingerHasTgt.Length < vn ) return;
		var dstHand = _worldPose[handIdx].WithScale( 1f );
		for ( int t = 0; t < vn; t++ )
		{
			int i = _topoOrder[t];
			if ( !_fingerHasTgt[i] || _isShrunk[i] ) continue;
			int fg = _isFingerBone[i];
			if ( fg == 0 ) continue;
			bool boneIsLeft = fg is 1 or 4 or 6 or 8 or 10;
			if ( boneIsLeft != isLeft ) continue;

			if ( weight >= 0.999f )
			{
				_worldPose[i] = _fingerTgtWorld[i].WithScale( 1f );
				continue;
			}
			int p = _parentIdx[i];
			if ( p < 0 || p >= vn ) continue;
			var curParent = (p == handIdx) ? dstHand : _fingerCurWorld[p].WithScale( 1f );
			var tgtParent = (p == handIdx) ? dstHand : (_fingerHasTgt[p] ? _fingerTgtWorld[p].WithScale( 1f ) : curParent);
			var curLoc = curParent.ToLocal( _fingerCurWorld[i].WithScale( 1f ) );
			var tgtLoc = tgtParent.ToLocal( _fingerTgtWorld[i].WithScale( 1f ) );
			var blendedLoc = global::Transform.Lerp( curLoc, tgtLoc, weight, true ).WithScale( 1f );
			_worldPose[i] = _worldPose[p].WithScale( 1f ).ToWorld( blendedLoc ).WithScale( 1f );
		}
	}

	private Transform GetStandardHandWorld( int handIdx )
	{
		var h = _worldPose[handIdx].WithScale( 1f );
		if ( _useAnmRotDelta && handIdx < _anmBoneDelta.Length )
			h.Rotation = (h.Rotation * _anmBoneDelta[handIdx].Inverse).Normal;
		return h;
	}

	private void ApplyNamedHandPose( string poseName, bool isLeft, float weight )
	{
		var table = isLeft ? ZFingerPoses.Left : ZFingerPoses.Right;
		if ( !table.TryGetValue( poseName, out var bones ) ) return;
		int handIdx = isLeft ? _lHandV : _rHandV;
		int vn = _bindLocal.Length;
		if ( handIdx < 0 || handIdx >= vn || _fingerHasTgt.Length < vn ) return;

		Array.Copy( _worldPose, _fingerCurWorld, vn );
		Array.Clear( _fingerHasTgt );

		var handStd = GetStandardHandWorld( handIdx );
		foreach ( var (bName, rel) in bones )
		{
			if ( _nameToIdx.TryGetValue( bName, out int vi ) && !_isShrunk[vi] )
			{
				var wt = handStd.ToWorld( rel ).WithScale( 1f );
				if ( _useAnmRotDelta && vi < _anmBoneDelta.Length )
					wt.Rotation = (wt.Rotation * _anmBoneDelta[vi]).Normal;
				_fingerTgtWorld[vi] = wt;
				_fingerHasTgt[vi] = true;
			}
		}

		// ZFingerPoses (from cl_bones.lua) omits Finger3 (ring) and Finger4 (pinky) on 8 of 9 presets;
		// derive natural ring/pinky curl from Finger2's bind-relative flexion so they never stick straight out in T-pose.
		string pfx = isLeft ? "ValveBiped.Bip01_L_" : "ValveBiped.Bip01_R_";
		var handTx = _worldPose[handIdx].WithScale( 1f );
		if ( _nameToIdx.TryGetValue( pfx + "Finger2", out int i20 ) && _fingerHasTgt[i20]
			&& _nameToIdx.TryGetValue( pfx + "Finger21", out int i21 ) && _fingerHasTgt[i21]
			&& _nameToIdx.TryGetValue( pfx + "Finger22", out int i22 ) && _fingerHasTgt[i22] )
		{
			var r20 = (handTx.Rotation.Inverse * _fingerTgtWorld[i20].Rotation).Normal;
			var d0 = (_bindLocal[i20].Rotation.Inverse * r20).Normal;
			var r21 = (_fingerTgtWorld[i20].Rotation.Inverse * _fingerTgtWorld[i21].Rotation).Normal;
			var d1 = (_bindLocal[i21].Rotation.Inverse * r21).Normal;
			var r22 = (_fingerTgtWorld[i21].Rotation.Inverse * _fingerTgtWorld[i22].Rotation).Normal;
			var d2 = (_bindLocal[i22].Rotation.Inverse * r22).Normal;

			ApplyDerivedFingerTarget( pfx + "Finger3", bones, handTx, d0, d1, d2 );
			ApplyDerivedFingerTarget( pfx + "Finger4", bones, handTx, d0, d1, d2 );
		}

		BlendFingerTargets( handIdx, isLeft, weight );
	}

	private void ApplyDerivedFingerTarget( string baseName, Dictionary<string, Transform> poseBones, Transform handTx, Rotation d0, Rotation d1, Rotation d2 )
	{
		if ( poseBones.ContainsKey( baseName ) ) return;
		if ( !_nameToIdx.TryGetValue( baseName, out int i0 ) || _isShrunk[i0] ) return;
		var t0 = handTx.ToWorld( new Transform( _bindLocal[i0].Position, (_bindLocal[i0].Rotation * d0).Normal, 1f ) ).WithScale( 1f );
		_fingerTgtWorld[i0] = t0;
		_fingerHasTgt[i0] = true;
		if ( !_nameToIdx.TryGetValue( baseName + "1", out int i1 ) || _isShrunk[i1] ) return;
		var t1 = t0.ToWorld( new Transform( _bindLocal[i1].Position, (_bindLocal[i1].Rotation * d1).Normal, 1f ) ).WithScale( 1f );
		_fingerTgtWorld[i1] = t1;
		_fingerHasTgt[i1] = true;
		if ( !_nameToIdx.TryGetValue( baseName + "2", out int i2 ) || _isShrunk[i2] ) return;
		_fingerTgtWorld[i2] = t1.ToWorld( new Transform( _bindLocal[i2].Position, (_bindLocal[i2].Rotation * d2).Normal, 1f ) ).WithScale( 1f );
		_fingerHasTgt[i2] = true;
	}

	private void CopyFingersFromWeapon( SkinnedModelRenderer wep, Transform[] liveWorld, bool copyL, bool copyR, float wL, float wR )
	{
		if ( !copyL && !copyR ) return;
		var wm = wep.Model;
		if ( _cachedWepModel != wm || _valveToWepBone.Length != _bindLocal.Length )
		{
			_cachedWepModel = wm;
			_valveToWepBone = new int[_bindLocal.Length];
			Array.Fill( _valveToWepBone, -1 );
			var wepByNorm = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
			foreach ( var wb in wm.Bones.AllBones )
			{
				if ( string.IsNullOrEmpty( wb.Name ) ) continue;
				wepByNorm[wb.Name] = wb.Index;
				wepByNorm[NormalizeTpikBoneName( wb.Name )] = wb.Index;
				string san = ZBoneUtil.Sanitize( wb.Name );
				if ( !ReferenceEquals( san, wb.Name ) ) wepByNorm.TryAdd( san, wb.Index );
			}
			_wepLHandIdx = wepByNorm.TryGetValue( "ValveBiped.Bip01_L_Hand", out var li ) ? li : -1;
			_wepRHandIdx = wepByNorm.TryGetValue( "ValveBiped.Bip01_R_Hand", out var ri ) ? ri : -1;
			for ( int i = 0; i < _boneNames.Length; i++ )
			{
				if ( _isFingerBone[i] == 0 ) continue;
				string bn = _boneNames[i];
				if ( wepByNorm.TryGetValue( bn, out int wi )
					|| wepByNorm.TryGetValue( NormalizeTpikBoneName( bn ), out wi )
					|| wepByNorm.TryGetValue( ZBoneUtil.Sanitize( bn ), out wi ) )
					_valveToWepBone[i] = wi;
			}
		}

		bool hasLive = liveWorld is not null && liveWorld.Length == wm.BoneCount;
		var wBind = hasLive ? null : GetBindModelSpace( wm );
		var wepTx = wep.WorldTransform;
		// Preserve source hand scale so weapons with FakeScale/ModelScale2 != 1 never stretch/shrink copied player fingers!
		Transform GetWepBoneRaw( int wi ) => hasLive ? liveWorld[wi] : wepTx.ToWorld( wBind[wi] );

		bool hasSrcL = copyL && _wepLHandIdx >= 0 && _lHandV >= 0;
		bool hasSrcR = copyR && _wepRHandIdx >= 0 && _rHandV >= 0;
		if ( !hasSrcL && !hasSrcR ) return;

		var srcL = hasSrcL ? GetWepBoneRaw( _wepLHandIdx ) : global::Transform.Zero;
		var srcR = hasSrcR ? GetWepBoneRaw( _wepRHandIdx ) : global::Transform.Zero;
		if ( hasSrcL && (!IsValidTx( srcL ) || srcL.Scale.x < 0.001f) ) srcL = srcL.WithScale( 1f );
		if ( hasSrcR && (!IsValidTx( srcR ) || srcR.Scale.x < 0.001f) ) srcR = srcR.WithScale( 1f );
		var dstL = hasSrcL ? GetStandardHandWorld( _lHandV ) : global::Transform.Zero;
		var dstR = hasSrcR ? GetStandardHandWorld( _rHandV ) : global::Transform.Zero;

		int vn = _bindLocal.Length;
		Array.Copy( _worldPose, _fingerCurWorld, vn );
		Array.Clear( _fingerHasTgt );

		for ( int i = 0; i < _valveToWepBone.Length; i++ )
		{
			int wi = _valveToWepBone[i];
			if ( wi < 0 || _isShrunk[i] ) continue;
			int fg = _isFingerBone[i];
			bool isLeft = fg is 1 or 4 or 6 or 8 or 10;
			if ( isLeft )
			{
				if ( !hasSrcL ) continue;
				var rel = srcL.ToLocal( GetWepBoneRaw( wi ) );
				if ( IsValidTx( rel ) )
				{
					var wt = dstL.ToWorld( rel.WithScale( 1f ) ).WithScale( 1f );
					if ( _useAnmRotDelta && i < _anmBoneDelta.Length ) wt.Rotation = (wt.Rotation * _anmBoneDelta[i]).Normal;
					_fingerTgtWorld[i] = wt;
					_fingerHasTgt[i] = true;
				}
			}
			else
			{
				if ( !hasSrcR ) continue;
				var rel = srcR.ToLocal( GetWepBoneRaw( wi ) );
				if ( IsValidTx( rel ) )
				{
					var wt = dstR.ToWorld( rel.WithScale( 1f ) ).WithScale( 1f );
					if ( _useAnmRotDelta && i < _anmBoneDelta.Length ) wt.Rotation = (wt.Rotation * _anmBoneDelta[i]).Normal;
					_fingerTgtWorld[i] = wt;
					_fingerHasTgt[i] = true;
				}
			}
		}

		if ( hasSrcL ) BlendFingerTargets( _lHandV, isLeft: true, wL );
		if ( hasSrcR ) BlendFingerTargets( _rHandV, isLeft: false, wR );
	}

	private void CopyFingersFromBank( ZAnimBank bank, Vector3[] modelPos, Rotation[] modelRot, bool copyL, bool copyR, float wL, float wR, bool useLeftCache = false )
	{
		if ( (!copyL && !copyR) || bank is null || modelPos is null || modelRot is null ) return;
		int bn = bank.Bones.Length;
		if ( modelPos.Length < bn || modelRot.Length < bn ) return;

		int[] map;
		int bankLIdx, bankRIdx;
		if ( useLeftCache )
		{
			if ( _cachedLeftFingerBank != bank || _valveToLeftBankBone.Length != _bindLocal.Length )
			{
				_cachedLeftFingerBank = bank;
				_valveToLeftBankBone = new int[_bindLocal.Length];
				Array.Fill( _valveToLeftBankBone, -1 );
				var bankByNorm = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
				for ( int bi = 0; bi < bn; bi++ )
				{
					string nm = bank.Bones[bi].Name;
					if ( string.IsNullOrEmpty( nm ) ) continue;
					bankByNorm[nm] = bi;
					bankByNorm[NormalizeTpikBoneName( nm )] = bi;
					string san = ZBoneUtil.Sanitize( nm );
					if ( !ReferenceEquals( san, nm ) ) bankByNorm.TryAdd( san, bi );
				}
				_leftBankLHandIdx = bankByNorm.TryGetValue( "ValveBiped.Bip01_L_Hand", out var li ) ? li : -1;
				for ( int i = 0; i < _boneNames.Length; i++ )
				{
					if ( _isFingerBone[i] == 0 ) continue;
					string bnm = _boneNames[i];
					if ( bankByNorm.TryGetValue( bnm, out int bi )
						|| bankByNorm.TryGetValue( NormalizeTpikBoneName( bnm ), out bi )
						|| bankByNorm.TryGetValue( ZBoneUtil.Sanitize( bnm ), out bi ) )
						_valveToLeftBankBone[i] = bi;
				}
			}
			map = _valveToLeftBankBone;
			bankLIdx = _leftBankLHandIdx;
			bankRIdx = -1;
		}
		else
		{
			if ( _cachedFingerBank != bank || _valveToBankBone.Length != _bindLocal.Length )
			{
				_cachedFingerBank = bank;
				_valveToBankBone = new int[_bindLocal.Length];
				Array.Fill( _valveToBankBone, -1 );
				var bankByNorm = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
				for ( int bi = 0; bi < bn; bi++ )
				{
					string nm = bank.Bones[bi].Name;
					if ( string.IsNullOrEmpty( nm ) ) continue;
					bankByNorm[nm] = bi;
					bankByNorm[NormalizeTpikBoneName( nm )] = bi;
					string san = ZBoneUtil.Sanitize( nm );
					if ( !ReferenceEquals( san, nm ) ) bankByNorm.TryAdd( san, bi );
				}
				_bankLHandIdx = bankByNorm.TryGetValue( "ValveBiped.Bip01_L_Hand", out var li ) ? li : -1;
				_bankRHandIdx = bankByNorm.TryGetValue( "ValveBiped.Bip01_R_Hand", out var ri ) ? ri : -1;
				for ( int i = 0; i < _boneNames.Length; i++ )
				{
					if ( _isFingerBone[i] == 0 ) continue;
					string bnm = _boneNames[i];
					if ( bankByNorm.TryGetValue( bnm, out int bi )
						|| bankByNorm.TryGetValue( NormalizeTpikBoneName( bnm ), out bi )
						|| bankByNorm.TryGetValue( ZBoneUtil.Sanitize( bnm ), out bi ) )
						_valveToBankBone[i] = bi;
				}
			}
			map = _valveToBankBone;
			bankLIdx = _bankLHandIdx;
			bankRIdx = _bankRHandIdx;
		}

		bool hasSrcL = copyL && bankLIdx >= 0 && _lHandV >= 0;
		bool hasSrcR = copyR && bankRIdx >= 0 && _rHandV >= 0;
		if ( !hasSrcL && !hasSrcR ) return;

		var srcL = hasSrcL ? new Transform( modelPos[bankLIdx], modelRot[bankLIdx].Normal, 1f ) : global::Transform.Zero;
		var srcR = hasSrcR ? new Transform( modelPos[bankRIdx], modelRot[bankRIdx].Normal, 1f ) : global::Transform.Zero;
		var dstL = hasSrcL ? GetStandardHandWorld( _lHandV ) : global::Transform.Zero;
		var dstR = hasSrcR ? GetStandardHandWorld( _rHandV ) : global::Transform.Zero;

		int vn = _bindLocal.Length;
		Array.Copy( _worldPose, _fingerCurWorld, vn );
		Array.Clear( _fingerHasTgt );

		for ( int i = 0; i < map.Length; i++ )
		{
			int bi = map[i];
			if ( bi < 0 || _isShrunk[i] ) continue;
			int fg = _isFingerBone[i];
			bool isLeft = fg is 1 or 4 or 6 or 8 or 10;
			var srcBone = new Transform( modelPos[bi], modelRot[bi].Normal, 1f );
			if ( isLeft )
			{
				if ( !hasSrcL ) continue;
				var rel = srcL.ToLocal( srcBone );
				if ( IsValidTx( rel ) )
				{
					var wt = dstL.ToWorld( rel.WithScale( 1f ) ).WithScale( 1f );
					if ( _useAnmRotDelta && i < _anmBoneDelta.Length ) wt.Rotation = (wt.Rotation * _anmBoneDelta[i]).Normal;
					_fingerTgtWorld[i] = wt;
					_fingerHasTgt[i] = true;
				}
			}
			else
			{
				if ( !hasSrcR ) continue;
				var rel = srcR.ToLocal( srcBone );
				if ( IsValidTx( rel ) )
				{
					var wt = dstR.ToWorld( rel.WithScale( 1f ) ).WithScale( 1f );
					if ( _useAnmRotDelta && i < _anmBoneDelta.Length ) wt.Rotation = (wt.Rotation * _anmBoneDelta[i]).Normal;
					_fingerTgtWorld[i] = wt;
					_fingerHasTgt[i] = true;
				}
			}
		}

		if ( hasSrcL ) BlendFingerTargets( _lHandV, isLeft: true, wL );
		if ( hasSrcR ) BlendFingerTargets( _rHandV, isLeft: false, wR );
	}

	protected override void OnDisabled()
	{
		if ( _fpShadowGo.IsValid() ) _fpShadowGo.Enabled = false;
	}

	protected override void OnDestroy()
	{
		if ( _fpShadowGo.IsValid() ) _fpShadowGo.Destroy();
		_fpShadowGo = null;
		_fpShadowSmr = null;
	}
}
