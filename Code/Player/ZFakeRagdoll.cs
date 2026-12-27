using Sandbox.Physics;

namespace ZCity;

/// <summary>
/// Hooks into s&amp;box Stage.UpdateBones at order -8 (strictly BEFORE SceneAnimationSystem at order 0
/// and right after ZAnimStageSystem at order -10) so fake ragdoll head-hiding, amputations, handcuffs prop,
/// and visual ragdoll arm TPIK SetBoneOverride poses upload on the exact same frame with zero 1-frame neck stretch.
/// </summary>
internal sealed class ZFakeRagdollBoneStageSystem : GameObjectSystem<ZFakeRagdollBoneStageSystem>
{
	public ZFakeRagdollBoneStageSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, -8, OnPreUpdateBones, "ZCity.FakeRagdollPreUpdateBones" );
	}

	private void OnPreUpdateBones()
	{
		if ( !Scene.IsValid() || Scene.IsEditor ) return;
		var fakes = ZFakeRagdoll.GetAllInScene( Scene );
		for ( int i = 0; i < fakes.Count; i++ )
		{
			var fake = fakes[i];
			if ( !fake.IsValid() || !fake.Active ) continue;
			if ( !fake.IsFaked && fake.OldRagdollObjectId == Guid.Empty ) continue;
			try
			{
				fake.ApplyVisualBoneOverrides();
			}
			catch { }
		}
	}
}

/// <summary>
/// Attached to each fake ragdoll physics bone GameObject (Host) to forward real Rubikon collisions
/// (including stationary ragdolls struck by fast props and limb hits) into ZFakeRagdoll.
/// </summary>
internal sealed class ZFakeRagdollImpactRelay : Component, Component.ICollisionListener
{
	public ZFakeRagdoll OwnerFake;
	public string BoneName = "spine_2";
	public ZHitGroup HitGroup = ZHitGroup.Chest;

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !OwnerFake.IsValid() ) return;
		OwnerFake.HandleBodyCollision( BoneName, HitGroup, collision );
	}
}

/// <summary>
/// Exact Z-City conscious ragdoll ("fake") system (lua/homigrad/fake/*, sv_brainfuck.lua,
/// weapon_hammer.lua, weapon_ducttape.lua, weapon_handcuffs.lua, weapon_taser.lua).
/// - 15-bone ValveBiped ragdoll with exact hg.IdealMassPlayer masses (4kg fallback) &amp; DragCoefficient 0.2
/// - Rubikon-calibrated ComputeShadowControl using exact mass &amp; principal inertia tensor (NaN/speed guarded)
/// - All sv_control.lua blocks in exact execution order (including 0.5s FakeUp crouch &amp; SmoothUnfake 0.8s SLERP)
/// - Real Sandbox.Physics.FixedJoint welds for BOTH static world (Scene.PhysicsWorld.Body) &amp; dynamic bodies
/// - Exact W/S equal-and-opposite pull (2000) / push (1200) on welded hands ONLY (no ungrabbed belly-crawl!)
/// - A/D stop-drop-and-roll ONLY while on fire, Ctrl leg tuck &amp; alternating kick, >350 HU/s flailing
/// - Shift+Alt two-hand neck choking w/ guilt attribution, handcuff behind-back weld + 3D w_handcuffs.mdl, hg.BreakNeck
/// - Per-bone physical nail (9000 + 3000/nail, 20 tries, 15 slash dmg, Hammer Mode 2 pull) &amp; duct-tape (5 tries, knife cut) constraints
/// - Stage.UpdateBones(-8) zero-lag head hiding (1P/3P-ADS/1P-spectator), amputations, and visual ragdoll arm TPIK
/// - Multiplayer [Rpc.Broadcast] ragdoll impact/foley/choke/grab/tape/neck-snap audio &amp; looping tazer.wav
/// </summary>
public sealed partial class ZFakeRagdoll : Component
{
	private static readonly List<ZFakeRagdoll> _all = new();
	private static Scene _registryScene;

	public static IReadOnlyList<ZFakeRagdoll> All => GetAllInScene( Game.ActiveScene );

	public static IReadOnlyList<ZFakeRagdoll> GetAllInScene( Scene scene )
	{
		EnsureRegistryScene( scene );
		for ( int i = _all.Count - 1; i >= 0; i-- )
		{
			var f = _all[i];
			if ( !f.IsValid() || !f.Active || f.Scene != scene )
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
		foreach ( var f in scene.GetAllComponents<ZFakeRagdoll>() )
		{
			if ( f.IsValid() && f.Active )
				_all.Add( f );
		}
	}

	// Rubikon calibration multipliers (verified against live 1:1 Rubikon impulse/inertia telemetry)
	public static float ShadowLinearScale { get; set; } = 1.00f;
	public static float ShadowAngularScale { get; set; } = 1.00f;
	public static float PullImpulseScale { get; set; } = 1.05f;
	public static float VPhysImpulseScale { get; set; } = 0.48f;
	public static float RecoilPelvisScale { get; set; } = 0.085f;
	public static float RecoilHandScale { get; set; } = 0.11f;
	public static float RagdollColliderFriction { get; set; } = 0.65f;
	public static float WorldWeldStrength { get; set; } = 10000f * 12f;

	[Sync( SyncFlags.FromHost )] public bool IsFaked { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsValveRagdoll { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid RagdollObjectId { get; set; }
	[Sync( SyncFlags.FromHost )] public Guid OldRagdollObjectId { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 SyncedPelvisPos { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 SyncedHeadPos { get; set; }
	[Sync( SyncFlags.FromHost )] public Rotation SyncedHeadRot { get; set; }
	[Sync( SyncFlags.FromHost )] public float Power { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float LastUnfakeTime { get; set; }
	[Sync( SyncFlags.FromHost )] public Rotation LastUnfakeHeadRot { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsGrabbingLeft { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsGrabbingRight { get; set; }
	[Sync( SyncFlags.FromHost )] public float UnfakeStartTime { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsNeckBroken { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SyncedHandcuffed { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsTasedActive { get; set; }

	public GameObject RagdollObject { get; private set; }
	public ModelPhysics RagdollPhysics { get; private set; }
	public SkinnedModelRenderer RagdollRenderer { get; private set; }
	public SkinnedModelRenderer OldRagdollRenderer { get; private set; }

	/// <summary>Optional external jump-input hook for RagdollCombat (e.g. synced NetInputJump from ZPlayer).</summary>
	public bool RagdollCombatJumpInput { get; set; }
	/// <summary>Optional external decerebrate posturing flag from ZOrganism severe brain trauma (sv_organism.lua:473-488).</summary>
	public bool IsPosturing { get; set; }
	/// <summary>Optional external head-hide override (e.g. from custom camera/spectator mode).</summary>
	public bool ForceHideHeadExternal { get; set; }

	private float _lastSyncedUnfakeStartTime;
	private float _localUnfakeStartTime;

	private float GetUnfakeElapsed()
	{
		if ( UnfakeStartTime <= 0f ) return 999f;
		if ( Networking.IsHost )
		{
			float e = Time.Now - UnfakeStartTime;
			return e >= 0f ? e : 999f;
		}
		if ( UnfakeStartTime != _lastSyncedUnfakeStartTime )
		{
			_lastSyncedUnfakeStartTime = UnfakeStartTime;
			_localUnfakeStartTime = Time.Now;
		}
		if ( _localUnfakeStartTime <= 0f ) return 999f;
		float ce = Time.Now - _localUnfakeStartTime;
		return ce >= 0f ? ce : 999f;
	}

	/// <summary>0.5s post-FakeUp forced crouch window (exact sv_tier_0.lua:740-745 timer.Simple(0.5, "-duck")).</summary>
	public bool IsUnfaking => UnfakeStartTime > 0f && GetUnfakeElapsed() < 0.5f;
	/// <summary>0.85s SmoothUnfake SLERP &amp; camera rise window (lingering ragdoll lives 1.0s).</summary>
	public bool IsGettingUp => UnfakeStartTime > 0f && GetUnfakeElapsed() < 0.85f;
	public bool HasLeftWeld => _leftWeld is not null && IsGrabbingLeft;
	public bool HasRightWeld => _rightWeld is not null && IsGrabbingRight;
	public bool HasNails => _nailConstraints.Count > 0;
	public bool HasDuctTape => _tapeConstraints.Count > 0;

	private sealed class RestraintConstraint
	{
		public string BoneName;
		public Vector3 HitPos;
		public PhysicsBody AnchorBody;
		public GameObject AnchorObject;
		public bool AnchorIsWorld;
		public PhysicsJoint Joint;
		public float Strength;
		public bool IsNail;
	}

	private GameObject _oldRagdollObject;
	private ModelPhysics _oldRagdollPhysics;
	private GameObject _cuffPropGo;
	private SoundHandle _taserLoopHandle;

	private readonly List<(string Bone, Vector3 Force, float Until, float Duration)> _queuedForces = new();
	private readonly List<RestraintConstraint> _nailConstraints = new();
	private readonly List<RestraintConstraint> _tapeConstraints = new();
	private readonly Dictionary<string, float> _hitBones = new( StringComparer.OrdinalIgnoreCase );
	private PhysicsJoint _leftWeld;
	private PhysicsJoint _rightWeld;
	private PhysicsJoint _cuffWeld;
	private PhysicsJoint _neckJoint;

	private float _fakeCooldown;
	private float _enteredAt;
	private float _nextPowerUpdate;
	private float _nextCollisionCheck;
	private float _nextFencingTick;
	private float _fencingTrackedUntil;
	private float _fencingDuration = 5f;
	private float _handsStunUntil;
	private float _leftGrabCd;
	private float _rightGrabCd;
	private float _nextHandDoorUse;
	private float _leftStamMod = 0.5f;
	private float _rightStamMod = 1.0f;
	private Vector3 _leftGrabPoint;
	private Vector3 _rightGrabPoint;
	private Vector3 _leftGrabNormal = Vector3.Up;
	private Vector3 _rightGrabNormal = Vector3.Up;
	private Vector3 _leftGrabLocalAnchor;
	private Vector3 _rightGrabLocalAnchor;
	private PhysicsBody _leftGrabBody;
	private PhysicsBody _rightGrabBody;
	private GameObject _leftGrabObj;
	private GameObject _rightGrabObj;
	private bool _leftGrabIsWorld;
	private bool _rightGrabIsWorld;
	private bool _leftGrabIsKeyframed;
	private bool _rightGrabIsKeyframed;
	private ZDoor _leftGrabDoor;
	private ZDoor _rightGrabDoor;
	private Rotation _leftGrabDoorRot = Rotation.Identity;
	private Rotation _rightGrabDoorRot = Rotation.Identity;
	private ZFakeRagdoll _leftChokeTarget;
	private ZFakeRagdoll _rightChokeTarget;
	private ZFakeRagdoll _chokingTarget;
	private bool _playedChokeSfx;
	private bool _notifiedChokeOtrub;
	private float _nextChokeHarm;
	private float _nextImpactDmg;
	private float _lastImpactTime;
	private float _nextFallFoley;
	private float _nextBodyThud;
	private float _nextLowStamWarn;
	private bool _savedFlashlight;
	private bool _cuffActive;
	private bool _jumpedFake;
	private bool _isFastCollision;
	private Vector3 _lastStandingPos;
	private float _lastStandingTime = -1f;
	private Vector3 _trackedStandingVel;
	private Vector3 _pendingInitVel;
	private Vector3? _pendingInitExtraImpulse;
	private bool _pendingInitVelCheck;
	private bool _hadHeadHidden;
	private bool _hadTpikR;
	private bool _hadTpikL;
	private bool _wasCurledL;
	private bool _wasCurledR;
	private float _lastBoneOverrideTime = -1f;

	// Cached "eyes" attachment offset from ValveBiped.Bip01_Head1
	private Model _cachedEyesModel;
	private bool _hasEyesLocal;
	private Transform _headToEyesLocal;

	// Visual ragdoll arm TPIK state (pushed by ZWeaponController or auto-sampled in ApplyVisualBoneOverrides)
	private float _visualTpikStamp = -1f;
	private bool _visualTpikRightEnabled;
	private bool _visualTpikLeftEnabled;
	private Transform _visualTpikRightHand;
	private Transform _visualTpikLeftHand;
	private SkinnedModelRenderer _visualTpikFingerSource;
	private Transform[] _visualTpikWeaponBones;
	private string _visualTpikHoldPoseL;
	private string _visualTpikHoldPoseR;
	private bool _visualTpikCurlR;
	private bool _visualTpikCurlL;
	private readonly Dictionary<string, Transform> _visualTpikBoneCache = new( StringComparer.OrdinalIgnoreCase );

	private ZPlayer _cachedPlayer;
	public ZPlayer Player => _cachedPlayer.IsValid() ? _cachedPlayer : (_cachedPlayer = GetComponent<ZPlayer>());

	private static readonly string[] LeftFinger1 = [ "ValveBiped.Bip01_L_Finger11", "ValveBiped.Bip01_L_Finger21", "ValveBiped.Bip01_L_Finger31", "ValveBiped.Bip01_L_Finger41" ];
	private static readonly string[] RightFinger1 = [ "ValveBiped.Bip01_R_Finger11", "ValveBiped.Bip01_R_Finger21", "ValveBiped.Bip01_R_Finger31", "ValveBiped.Bip01_R_Finger41" ];
	private static readonly string[] TaserBones =
	[
		"arm_upper_L", "arm_lower_L", "hand_L", "arm_upper_R", "arm_lower_R", "hand_R",
		"leg_upper_R", "leg_lower_R", "leg_upper_L", "leg_lower_L"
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

	private static readonly string[] ChokeFleshImpacts =
	[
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

	/// <summary>
	/// Pushes explicit animated weapon hand/finger targets for visual ragdoll arm TPIK (called by ZWeaponController.Transform
	/// at Stage.UpdateBones(-10), consumed cleanly by ApplyVisualBoneOverrides at Stage.UpdateBones(-8)).
	/// </summary>
	public void SetVisualTpikTargets(
		bool rightEnabled,
		Transform rightHandWorld,
		bool leftEnabled,
		Transform leftHandWorld,
		SkinnedModelRenderer weaponFingerSource = null,
		Transform[] weaponLiveBones = null,
		string holdPoseL = null,
		string holdPoseR = null,
		bool curlGripR = false,
		bool curlGripL = false )
	{
		_visualTpikStamp = Time.Now;
		_visualTpikRightEnabled = rightEnabled;
		_visualTpikLeftEnabled = leftEnabled;
		_visualTpikRightHand = rightHandWorld;
		_visualTpikLeftHand = leftHandWorld;
		_visualTpikFingerSource = weaponFingerSource;
		_visualTpikWeaponBones = weaponLiveBones;
		_visualTpikHoldPoseL = holdPoseL;
		_visualTpikHoldPoseR = holdPoseR;
		_visualTpikCurlR = curlGripR;
		_visualTpikCurlL = curlGripL;
	}

	/// <summary>Records a 2-second localized RagdollCombat limpness window on a struck ragdoll bone (sv_control.lua:209-219).</summary>
	public void RecordBoneHit( string boneName )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( boneName ) ) return;
		float until = Time.Now + 2f;
		_hitBones[boneName] = until;
		string sanBone = ZBoneUtil.Sanitize( boneName );
		if ( !ReferenceEquals( sanBone, boneName ) ) _hitBones[sanBone] = until;
		var vb = ZValveBipedRetarget.ToValveBoneName( boneName );
		if ( !string.IsNullOrEmpty( vb ) )
		{
			_hitBones[vb] = until;
			string sanVb = ZBoneUtil.Sanitize( vb );
			if ( !ReferenceEquals( sanVb, vb ) ) _hitBones[sanVb] = until;
		}
	}

	public bool TryGetNeckBoneWorld( out Transform tx )
	{
		if ( RagdollRenderer.IsValid() )
		{
			var bo = ZBoneUtil.GetBoneObject( RagdollRenderer, "ValveBiped.Bip01_Neck1" );
			if ( bo.IsValid() && IsFinite( bo.WorldPosition ) && IsFinite( bo.WorldRotation ) )
			{
				tx = bo.WorldTransform;
				return true;
			}
			if ( ZBoneUtil.TryGetBoneTransform( RagdollRenderer, "ValveBiped.Bip01_Neck1", out tx ) && IsFinite( tx.Position ) && IsFinite( tx.Rotation ) )
				return true;
		}
		tx = global::Transform.Zero;
		return false;
	}

	/// <summary>
	/// Live "eyes" attachment transform computed from live Head1 bone (exact follow:GetAttachment("eyes") parity
	/// across citizens, combine, females, Slugcat, and Protogen — never stale bind pose and unaffected by head shrink).
	/// </summary>
	public Transform GetEyesTransform()
	{
		if ( RagdollRenderer.IsValid() && RagdollRenderer.Model is not null )
		{
			if ( _cachedEyesModel != RagdollRenderer.Model )
			{
				_cachedEyesModel = RagdollRenderer.Model;
				_hasEyesLocal = false;
				var eyesAtt = RagdollRenderer.Model.GetAttachment( "eyes" );
				var headBone = ZBoneUtil.GetBone( RagdollRenderer.Model, "ValveBiped.Bip01_Head1" ) ?? ZBoneUtil.GetBone( RagdollRenderer.Model, "head" );
				if ( eyesAtt.HasValue && headBone is not null )
				{
					var att = eyesAtt.Value.WithScale( 1f );
					var headBind = headBone.LocalTransform.WithScale( 1f );
					if ( IsFinite( att.Position ) && IsFinite( att.Rotation ) && att.Position.LengthSquared > 0.25f )
					{
						var asModelSpace = headBind.ToLocal( att );
						if ( IsFinite( asModelSpace.Position ) && IsFinite( asModelSpace.Rotation ) && asModelSpace.Position.Length <= 12f )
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

			var vbo = ZBoneUtil.GetBoneObject( RagdollRenderer, "ValveBiped.Bip01_Head1" );
			if ( vbo.IsValid() && IsFinite( vbo.WorldPosition ) && IsFinite( vbo.WorldRotation ) )
			{
				var h = vbo.WorldTransform.WithScale( 1f );
				var faceRot = Rotation.LookAt( h.Rotation.Right, h.Rotation.Forward );
				if ( _hasEyesLocal )
				{
					var eyesTx = h.ToWorld( _headToEyesLocal );
					bool rotOk = IsFinite( eyesTx.Rotation )
						&& Vector3.Dot( eyesTx.Rotation.Forward, faceRot.Forward ) > 0.7f
						&& Vector3.Dot( eyesTx.Rotation.Up, faceRot.Up ) > 0.7f;
					return rotOk ? eyesTx : new Transform( IsFinite( eyesTx.Position ) ? eyesTx.Position : (h.Position + h.Rotation.Forward * 3.5f + h.Rotation.Right * 3.2f), faceRot );
				}
				return new Transform( h.Position + h.Rotation.Forward * 3.5f + h.Rotation.Right * 3.2f, faceRot );
			}
			var hbo = ZBoneUtil.GetBoneObject( RagdollRenderer, "head" );
			if ( hbo.IsValid() && IsFinite( hbo.WorldPosition ) && IsFinite( hbo.WorldRotation ) )
			{
				var h = hbo.WorldTransform.WithScale( 1f );
				var faceRot = Rotation.LookAt( h.Rotation.Up, h.Rotation.Forward );
				if ( _hasEyesLocal )
				{
					var eyesTx = h.ToWorld( _headToEyesLocal );
					bool rotOk = IsFinite( eyesTx.Rotation )
						&& Vector3.Dot( eyesTx.Rotation.Forward, faceRot.Forward ) > 0.7f
						&& Vector3.Dot( eyesTx.Rotation.Up, faceRot.Up ) > 0.7f;
					return rotOk ? eyesTx : new Transform( IsFinite( eyesTx.Position ) ? eyesTx.Position : (h.Position + h.Rotation.Forward * 3.5f + h.Rotation.Up * 3.2f), faceRot );
				}
				return new Transform( h.Position + h.Rotation.Forward * 3.5f + h.Rotation.Up * 3.2f, faceRot );
			}
		}
		return GetHeadTransform();
	}

	/// <summary>Exact hg.AddForceRag (sh_utility.lua:1097-1117): linearly decaying impulse buffer over 0.25s.</summary>
	[Rpc.Broadcast]
	private void BroadcastRagdollSfxRpc( int kind, Vector3 pos, float vol, float pitch )
	{
		if ( Application.IsDedicatedServer || !IsFinite( pos ) ) return;
		float safeVol = Math.Clamp( float.IsFinite( vol ) ? vol : 0.6f, 0.05f, 1.2f );
		float safePitch = Math.Clamp( float.IsFinite( pitch ) ? pitch : 1f, 0.5f, 1.5f );

		switch ( kind )
		{
			case 0: // Neck snap
				ZGModContent.TryPlayMountedSound( ZGModAssets.SndNeckSnap, pos, safeVol, safePitch );
				break;
			case 1: // EnterFake body fall + clothes foley
				PlayGmodOrHl2Sound( Game.Random.FromArray( BodySoftImpacts ), pos, safeVol, safePitch );
				ZGModContent.PlayRandomMountedSound( ZGModAssets.ClothesFoley, pos, safeVol * 0.75f, Game.Random.Float( 0.94f, 1.06f ) );
				break;
			case 2: // Duct tape struggle
				ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/tape_friction{Game.Random.Int( 1, 3 )}.mp3.vsnd", pos, 0.65f, 1f );
				ZGModContent.PlayRandomMountedSound( ZGModAssets.ClothesFoley, pos, 0.55f, Game.Random.Float( 0.95f, 1.05f ) );
				break;
			case 3: // Choking flesh grab (fake/sv_control.lua:762 -> flesh_impact_hard3..6.wav)
				PlayGmodOrHl2Sound( Game.Random.FromArray( ChokeFleshImpacts ), pos, safeVol, safePitch );
				break;
			case 4: // Heavy world FallFoley + 1/3 flesh_impact_hard1..6.wav
				ZGModContent.PlayRandomMountedSound( ZGModAssets.FallFoley, pos, safeVol, safePitch );
				if ( Game.Random.Int( 1, 3 ) == 1 )
					PlayGmodOrHl2Sound( Game.Random.FromArray( FleshHardImpacts ), pos, 0.55f, Game.Random.Float( 0.85f, 1.05f ) );
				break;
			case 5: // Hand grab impact
				PlayGmodOrHl2Sound( Game.Random.FromArray( BodySoftImpacts ), pos, safeVol, safePitch );
				break;
			case 6: // Moderate body/limb impact thud
				PlayGmodOrHl2Sound( Game.Random.FromArray( safeVol >= 0.55f ? BodyHardImpacts : BodySoftImpacts ), pos, safeVol, safePitch );
				break;
		}
	}

	private static void PlayGmodOrHl2Sound( string relPath, Vector3 pos, float vol, float pitch )
	{
		if ( string.IsNullOrEmpty( relPath ) ) return;
		if ( !ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{relPath}.vsnd", pos, vol, pitch ) )
			ZGModContent.TryPlayMountedSound( $"mount://hl2/sound/{relPath}.vsnd", pos, vol, pitch );
	}

	/// <summary>Exact hg.BreakNeck (organism/tier_1/sv_input.lua:1544-1572) using exact model-bind neck pivot.</summary>
	private void DestroyOldRagdoll()
	{
		RemoveJoint( ref _neckJoint );
		if ( OldRagdollRenderer.IsValid() )
			OldRagdollRenderer.SceneModel?.ClearBoneOverrides();
		if ( _oldRagdollObject.IsValid() ) _oldRagdollObject.Destroy();
		_oldRagdollObject = null;
		_oldRagdollPhysics = null;
		OldRagdollRenderer = null;
		if ( Networking.IsHost ) OldRagdollObjectId = Guid.Empty;
	}

	private void DestroyCuffProp()
	{
		if ( _cuffPropGo.IsValid() ) _cuffPropGo.Destroy();
		_cuffPropGo = null;
	}

	private void StopTaserLoop()
	{
		if ( _taserLoopHandle.IsValid() )
		{
			try { _taserLoopHandle.Stop( 0.08f ); } catch { }
		}
		_taserLoopHandle = null;
	}

	public void ForceDestroyRagdoll()
	{
		ReleaseGrabs();
		RemoveJoint( ref _cuffWeld );
		RemoveJoint( ref _neckJoint );
		RemoveConstraintList( _nailConstraints );
		RemoveConstraintList( _tapeConstraints );
		_queuedForces.Clear();
		_hitBones.Clear();
		_cuffActive = false;
		_jumpedFake = false;
		_handsStunUntil = 0f;
		_nextLowStamWarn = 0f;
		_pendingInitVelCheck = false;
		_pendingInitVel = Vector3.Zero;
		_pendingInitExtraImpulse = null;
		_hadHeadHidden = false;
		_hadTpikR = false;
		_hadTpikL = false;
		_wasCurledL = false;
		_wasCurledR = false;
		DestroyCuffProp();
		StopTaserLoop();
		DestroyOldRagdoll();
		if ( RagdollObject.IsValid() ) RagdollObject.Destroy();
		RagdollObject = null;
		RagdollPhysics = null;
		RagdollRenderer = null;
		if ( Networking.IsHost )
		{
			RagdollObjectId = Guid.Empty;
			OldRagdollObjectId = Guid.Empty;
			UnfakeStartTime = 0f;
			SyncedHandcuffed = false;
			IsTasedActive = false;
			IsFaked = false;
		}
	}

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
		StopTaserLoop();
	}

	protected override void OnDestroy()
	{
		_all.Remove( this );
		ReleaseGrabs();
		RemoveJoint( ref _cuffWeld );
		RemoveJoint( ref _neckJoint );
		RemoveConstraintList( _nailConstraints );
		RemoveConstraintList( _tapeConstraints );
		_queuedForces.Clear();
		_hitBones.Clear();
		DestroyCuffProp();
		StopTaserLoop();
		if ( Networking.IsHost )
		{
			if ( RagdollObject.IsValid() ) RagdollObject.Destroy();
			if ( _oldRagdollObject.IsValid() ) _oldRagdollObject.Destroy();
		}
	}

	internal static void SanitizeRagdollBoneObjects( SkinnedModelRenderer smr )
	{
		if ( !smr.IsValid() || smr.Model is null ) return;
		foreach ( var b in smr.Model.Bones.AllBones )
		{
			var bo = smr.GetBoneObject( b.Index );
			if ( !bo.IsValid() ) continue;
			if ( !IsFinite( bo.LocalScale ) || bo.LocalScale.x < 0.5f || bo.LocalScale.x > 1.5f )
				bo.LocalScale = Vector3.One;
		}
	}

	// Exact hg.GetUpPos (sv_tier_0.lua:1039-1100): exact (-10,-10,0)..(10,10,36) hull (never traps in 36-37u ducts),
	// tests Vector3.Zero FIRST, then vertical probes + 50 random samples, drops 128u to floor & re-verifies landing.
	private void ResolveRemoteRagdoll()
	{
		if ( Networking.IsHost ) return;
		if ( IsFaked && RagdollObjectId != Guid.Empty && (!RagdollObject.IsValid() || RagdollObject.Id != RagdollObjectId) )
		{
			RagdollObject = Scene.Directory.FindByGuid( RagdollObjectId );
			RagdollRenderer = RagdollObject?.GetComponent<SkinnedModelRenderer>();
			RagdollPhysics = RagdollObject?.GetComponent<ModelPhysics>();
			_hadHeadHidden = false;
			_hadTpikR = false;
			_hadTpikL = false;
			_wasCurledL = false;
			_wasCurledR = false;
		}
	}

	private void ResolveRemoteOldRagdoll()
	{
		if ( Networking.IsHost ) return;
		if ( OldRagdollObjectId != Guid.Empty && UnfakeStartTime > 0f && GetUnfakeElapsed() < 1.0f )
		{
			if ( !OldRagdollRenderer.IsValid() || OldRagdollRenderer.GameObject.Id != OldRagdollObjectId )
			{
				var oldGo = Scene.Directory.FindByGuid( OldRagdollObjectId );
				OldRagdollRenderer = oldGo?.GetComponent<SkinnedModelRenderer>();
				if ( OldRagdollRenderer.IsValid() )
				{
					OldRagdollRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
					OldRagdollRenderer.SceneModel?.ClearBoneOverrides();
				}
			}
		}
		else if ( OldRagdollRenderer.IsValid() )
		{
			OldRagdollRenderer = null;
		}
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;

		// Continuous looping 3D tazer.wav on all clients while tased (weapon_taser.lua:215, 312)
		if ( IsFaked && IsTasedActive )
		{
			var pos = GetPelvisPosition();
			if ( !_taserLoopHandle.IsValid() || _taserLoopHandle.Finished )
			{
				var sf = ZGModContent.TryGetSoundFile( "mount://gmod/sound/tazer.wav.vsnd" );
				if ( sf is not null )
				{
					_taserLoopHandle = Sound.PlayFile( sf );
					if ( _taserLoopHandle.IsValid() )
					{
						var gameMixer = Sandbox.Audio.Mixer.FindMixerByName( "Game" );
						if ( gameMixer is not null ) _taserLoopHandle.TargetMixer = gameMixer;
						if ( IsFinite( pos ) ) _taserLoopHandle.Position = pos;
						_taserLoopHandle.ListenLocal = false;
						_taserLoopHandle.Volume = 0.72f;
						_taserLoopHandle.Distance = 900f;
						_taserLoopHandle.MinDistance = 48f;
						_taserLoopHandle.FalloffMode = SoundFalloffMode.Physical;
						_taserLoopHandle.Pitch = Game.Random.Float( 0.96f, 1.04f );
					}
				}
			}
			else if ( IsFinite( pos ) )
			{
				_taserLoopHandle.Position = pos;
			}
		}
		else if ( _taserLoopHandle.IsValid() )
		{
			StopTaserLoop();
		}

		// Sync 3D w_handcuffs.mdl visual prop on faked cuffed ragdoll (weapon_handcuffs.lua:115-125)
		bool wantCuffProp = IsFaked && SyncedHandcuffed && IsValveRagdoll && RagdollRenderer.IsValid();
		if ( wantCuffProp && !_cuffPropGo.IsValid() )
		{
			string cPath = ZGModContent.ResolvePath( "mount://gmod/models/weapons/spy/w_handcuffs.mdl.vmdl" )
				?? ZGModContent.ResolvePath( "mount://gmod/models/grinchfox/weapons/handcuffs/dropped_handcuffs.mdl.vmdl" );
			if ( !string.IsNullOrEmpty( cPath ) )
			{
				_cuffPropGo = new GameObject( true, "FakeRag_Handcuffs" ) { Parent = RagdollObject.IsValid() ? RagdollObject : GameObject, NetworkMode = NetworkMode.Never };
				_cuffPropGo.Tags.Add( "effect" );
				var mr = _cuffPropGo.AddComponent<ModelRenderer>();
				var mdl = ZGModContent.GetModelOrFallback( cPath, null, loaded =>
				{
					if ( mr.IsValid() ) { mr.Model = loaded; ZGModContent.FixMissingMaterials( mr, false ); }
				}, out bool ok );
				if ( ok && mdl is not null ) { mr.Model = mdl; ZGModContent.FixMissingMaterials( mr, false ); }
			}
		}
		else if ( !wantCuffProp && _cuffPropGo.IsValid() )
		{
			DestroyCuffProp();
		}
	}

	/// <summary>
	/// Called in Stage.UpdateBones(-8) (or from ZPlayer.PreBonesUpdate at -10), strictly BEFORE SceneAnimationSystem (0).
	/// Applies zero-lag head-hiding (1P / 3P-ADS / 1P-spectator), amputations, finger curl, handcuffs alignment,
	/// and visual ragdoll arm TPIK so necks never stretch and held weapons never float detached.
	/// </summary>
	public void ApplyVisualBoneOverrides()
	{
		float now = Time.Now;
		if ( MathF.Abs( now - _lastBoneOverrideTime ) < 1e-6f ) return;
		_lastBoneOverrideTime = now;

		var ply = Player;
		if ( !ply.IsValid() ) return;

		// Tag local player's ragdoll so PiP RT scope never draws our own body inside the lens
		if ( ply.IsLocalHuman && RagdollObject.IsValid() && !RagdollObject.Tags.Has( "localplayerbody" ) )
			RagdollObject.Tags.Add( "localplayerbody" );

		// Resolve remote Ragdoll & OldRagdollRenderer before Stage.UpdateBones(0) so frame 0 fake/unfake never pops
		ResolveRemoteRagdoll();
		ResolveRemoteOldRagdoll();

		if ( !IsFaked || !RagdollRenderer.IsValid() ) return;

		// Align 3D handcuffs prop onto live R_Hand (exact weapon_handcuffs.lua:116-120)
		if ( _cuffPropGo.IsValid() )
		{
			var rhBo = ZBoneUtil.GetBoneObject( RagdollRenderer, "ValveBiped.Bip01_R_Hand" );
			if ( rhBo.IsValid() && IsFinite( rhBo.WorldPosition ) && IsFinite( rhBo.WorldRotation ) )
			{
				_cuffPropGo.WorldPosition = rhBo.WorldPosition;
				_cuffPropGo.WorldRotation = RotateAroundWorld( rhBo.WorldRotation, rhBo.WorldRotation.Right, -20f );
			}
		}

		// Determine 1P / 3P-ADS / 1P-Spectator head hide (exact cl_fake.lua:339, 346 & sh_render.lua:108)
		bool isGoPro = ZConVars.GoProMode && ZConVars.AllowGoPro;
		bool is3pFake = ((ZConVars.ThirdPerson || ZConVars.RagdollCombat) && !ZConVars.FirstPersonRagdoll) || isGoPro;
		bool tpAdsShrink = (ZConVars.ThirdPerson || ZConVars.RagdollCombat) && !ZConVars.FirstPersonRagdoll
			&& !isGoPro && ply.ThirdPersonAimLerp <= 0.9f;
		bool localSpec1p = ZSpectator.LocalFirstPersonTarget == ply;
		bool hideHead = (ply.IsLocalHuman && (!is3pFake || tpAdsShrink))
			|| localSpec1p
			|| ForceHideHeadExternal
			|| ply.Organism?.HeadAmputated == true;

		// Check if visual ragdoll arm TPIK should be active this frame (sh_render.lua:76-81)
		bool useExplicitTpik = (now - _visualTpikStamp) < 0.06f && (_visualTpikRightEnabled || _visualTpikLeftEnabled);
		bool useFallbackTpik = false;
		Transform fbRightHand = global::Transform.Zero;
		Transform fbLeftHand = global::Transform.Zero;
		bool fbRight = false, fbLeft = false;

		var activeDef = ply.Inventory?.ActiveDef;
		bool isPistol = activeDef?.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver;
		bool weaponInUse = IsValveRagdoll && ply.Weapons.IsValid() && ply.Weapons.IsFakeWeaponInUse( ply );
		if ( !useExplicitTpik && weaponInUse && activeDef is not null
			&& activeDef.Category != ZWeaponCategory.Hands
			&& (activeDef.IsFirearm || activeDef.Category == ZWeaponCategory.Melee)
			&& ply.Weapons.DesiredGunPos != Vector3.Zero && IsFinite( ply.Weapons.DesiredGunPos ) )
		{
			var gunPos = ply.Weapons.DesiredGunPos;
			var gunRot = ply.Weapons.DesiredGunAng.ToRotation();
			if ( IsFinite( gunRot ) )
			{
				bool reloading = ply.Weapons.IsReloading || ply.Weapons.ShootgunReloadUntil > now;
				fbRight = !(ply.Organism?.RArmAmputated ?? false);
				fbRightHand = new Transform( gunPos, gunRot, 1f );
				fbLeft = activeDef.IsFirearm && !isPistol && !reloading && !HasLeftWeld && !(ply.Organism?.LArmAmputated ?? false);
				fbLeftHand = new Transform( gunPos + gunRot.Forward * 8.5f - gunRot.Up * 0.5f, gunRot * Rotation.FromAxis( Vector3.Forward, -90f ), 1f );
				useFallbackTpik = fbRight || fbLeft;
			}
		}

		bool wantTpikR = IsValveRagdoll && !(ply.Organism?.RArmAmputated ?? false)
			&& (useExplicitTpik
				? (_visualTpikRightEnabled && IsFinite( _visualTpikRightHand.Position ))
				: (useFallbackTpik && fbRight));
		bool wantTpikL = IsValveRagdoll && !(ply.Organism?.LArmAmputated ?? false) && !HasLeftWeld
			&& (useExplicitTpik
				? (_visualTpikLeftEnabled && IsFinite( _visualTpikLeftHand.Position ))
				: (useFallbackTpik && fbLeft));

		// Clear stale SceneModel overrides cleanly whenever head-hide OR EITHER arm's visual TPIK turns off
		// (prevents single-arm release—e.g. left hand grabbing while holding a gun—from freezing midair!)
		bool needClear = (!hideHead && _hadHeadHidden)
			|| (!wantTpikR && _hadTpikR)
			|| (!wantTpikL && _hadTpikL);
		if ( needClear )
		{
			RagdollRenderer.SceneModel?.ClearBoneOverrides();
			if ( !hideHead ) _hadHeadHidden = false;
			if ( !wantTpikR ) _hadTpikR = false;
			if ( !wantTpikL ) _hadTpikL = false;
		}

		string headBone = IsValveRagdoll ? "ValveBiped.Bip01_Head1" : "head";
		if ( hideHead )
		{
			_hadHeadHidden = true;
			ShrinkBoneTreeInPlace( RagdollRenderer, headBone );
		}

		if ( IsValveRagdoll && ply.Organism.IsValid() )
		{
			if ( ply.Organism.LArmAmputated ) ShrinkBoneTreeInPlace( RagdollRenderer, "ValveBiped.Bip01_L_Forearm" );
			if ( ply.Organism.RArmAmputated ) ShrinkBoneTreeInPlace( RagdollRenderer, "ValveBiped.Bip01_R_Forearm" );
			if ( ply.Organism.LLegAmputated ) ShrinkBoneTreeInPlace( RagdollRenderer, "ValveBiped.Bip01_L_Calf" );
			if ( ply.Organism.RLegAmputated ) ShrinkBoneTreeInPlace( RagdollRenderer, "ValveBiped.Bip01_R_Calf" );

			// Apply visual ragdoll arm TPIK onto RagdollRenderer (exact sh_render.lua:76-81 / cl_tpik.lua)
			_visualTpikBoneCache.Clear();
			if ( wantTpikR || wantTpikL )
			{
				var eyeRot = ply.IsLocalHuman ? ply.LocalEyeRotation : ply.SyncedEyeAngles.ToRotation();
				var fingerSrc = useExplicitTpik ? _visualTpikFingerSource : null;
				var fingerBones = useExplicitTpik ? _visualTpikWeaponBones : null;
				string defaultGunPose = activeDef?.IsFirearm == true ? (isPistol ? "pistol_hold" : "ak_hold") : null;
				string effPoseR = (useExplicitTpik && !string.IsNullOrEmpty( _visualTpikHoldPoseR )) ? _visualTpikHoldPoseR : defaultGunPose;
				string effPoseL = (useExplicitTpik && !string.IsNullOrEmpty( _visualTpikHoldPoseL )) ? _visualTpikHoldPoseL : defaultGunPose;
				bool effCurlR = (useExplicitTpik && _visualTpikCurlR) || (activeDef is not null && !activeDef.IsFirearm && activeDef.Category != ZWeaponCategory.Hands);
				bool effCurlL = useExplicitTpik && _visualTpikCurlL;

				if ( wantTpikR )
				{
					_hadTpikR = true;
					ApplyRagdollArmIk( RagdollRenderer, isRight: true, useExplicitTpik ? _visualTpikRightHand : fbRightHand, eyeRot, fingerSrc, fingerBones, effPoseR, effCurlR, _visualTpikBoneCache );
				}
				if ( wantTpikL )
				{
					_hadTpikL = true;
					ApplyRagdollArmIk( RagdollRenderer, isRight: false, useExplicitTpik ? _visualTpikLeftHand : fbLeftHand, eyeRot, fingerSrc, fingerBones, effPoseL, effCurlL, _visualTpikBoneCache );
				}
			}

			// Exact finger curl (sv_control.lua:368 -45 deg grab, sv_fake.lua:436 -90 deg gun) + low-stamina grip tremor
			bool holdingGun = activeDef?.IsFirearm == true;
			float tremor = (ply.Organism.Stamina < 50f) ? (MathF.Sin( now * 28f ) * 4f * (1f - ply.Organism.Stamina / 50f)) : 0f;
			if ( !wantTpikL )
			{
				if ( IsGrabbingLeft )
				{
					SetFingerCurl( RagdollRenderer, LeftFinger1, 0, -45f + tremor );
					_wasCurledL = true;
				}
				else if ( _wasCurledL )
				{
					SetFingerCurl( RagdollRenderer, LeftFinger1, 0, 0f );
					_wasCurledL = false;
				}
			}

			if ( !wantTpikR )
			{
				if ( IsGrabbingRight )
				{
					SetFingerCurl( RagdollRenderer, RightFinger1, 0, -45f - tremor );
					_wasCurledR = true;
				}
				else if ( holdingGun )
				{
					SetFingerCurl( RagdollRenderer, RightFinger1, 0, 0f );
					SetFingerCurl( RagdollRenderer, RightFinger1, 1, -90f );
					_wasCurledR = true;
				}
				else if ( _wasCurledR )
				{
					SetFingerCurl( RagdollRenderer, RightFinger1, 0, 0f );
					_wasCurledR = false;
				}
			}
		}

		// Live-sync any cloned BoneMerge overlays onto RagdollRenderer's live physics + visual TPIK bones
		// so Source 1 BoneMerge children NEVER hover frozen in standing bind pose or detach from aimed TPIK arms!
		if ( IsValveRagdoll && RagdollObject.IsValid() )
		{
			var tpikVis = _visualTpikBoneCache.Count > 0 ? _visualTpikBoneCache : null;
			foreach ( var ch in RagdollObject.Children )
			{
				if ( !ch.IsValid() || !ch.Enabled || !ch.Tags.Has( "clothing" ) ) continue;
				var cSmr = ch.GetComponent<SkinnedModelRenderer>();
				if ( cSmr.IsValid() && cSmr.BoneMergeTarget == RagdollRenderer )
					SyncBoneMergeChildToRagdoll( cSmr, RagdollRenderer, hideHead, headCollapseWorld: null, visualOverrides: tpikVis );
			}
		}
	}

	/// <summary>
	/// Analytical 2-bone ValveBiped arm IK written directly to RagdollRenderer SceneModel SetBoneOverride
	/// so aimed/held weapons sit in the ragdoll's hands in 1P and 3P while physics continues underneath.
	/// </summary>
	private static void ApplyRagdollArmIk(
		SkinnedModelRenderer smr,
		bool isRight,
		Transform targetHand,
		Rotation eyeRot,
		SkinnedModelRenderer fingerSource,
		Transform[] weaponLiveBones,
		string holdPose = null,
		bool curlGrip = false,
		Dictionary<string, Transform> visualCache = null )
	{
		if ( !smr.IsValid() || smr.Model is null || smr.SceneModel is null ) return;
		var mdl = smr.Model;
		var sm = smr.SceneModel;
		string side = isRight ? "R" : "L";

		var bUpper = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_UpperArm" );
		var bFore = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_Forearm" );
		var bHand = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_Hand" );
		if ( bUpper is null || bFore is null || bHand is null ) return;

		var boUpper = smr.GetBoneObject( bUpper.Index );
		if ( !boUpper.IsValid() || !IsFinite( boUpper.WorldPosition ) ) return;

		Vector3 s0 = boUpper.WorldPosition;
		// Guard against Frame-0 uninitialized BoneObject at world origin or distant dislocated arm
		if ( s0.LengthSquared < 1f && smr.WorldPosition.LengthSquared > 100f ) return;
		Vector3 torsoRef = TryGetTorsoAnchor( smr, out var trPos ) ? trPos : smr.WorldPosition;
		if ( IsFinite( torsoRef ) && s0.DistanceSquared( torsoRef ) > 64f * 64f ) return;
		float upperLen = Math.Clamp( bUpper.LocalTransform.Position.Distance( bFore.LocalTransform.Position ), 6f, 20f );
		float foreLen = Math.Clamp( bFore.LocalTransform.Position.Distance( bHand.LocalTransform.Position ), 6f, 20f );

		Vector3 handAnchor = targetHand.Position;
		Vector3 toEnd = handAnchor - s0;
		float dist = toEnd.Length;
		if ( !float.IsFinite( dist ) || dist > 120f ) return;
		Vector3 fbChord = isRight ? eyeRot.Right : eyeRot.Left;
		Vector3 chord = dist > 1e-4f ? (toEnd / dist) : fbChord;

		// Blend torso-anatomical elbow pole (ValveBiped Spine2: Forward=Up, Right=Back, Up=Left)
		// with eye-relative pole so supine/side-rolled elbows tuck cleanly outside ribs and never block 1P view!
		Vector3 eyePoleOffset = -eyeRot.Up * 12f + (isRight ? eyeRot.Right : eyeRot.Left) * 10f - eyeRot.Forward * 6f;
		Vector3 poleOffset = eyePoleOffset;
		var boSpine = ZBoneUtil.GetBoneObject( smr, "ValveBiped.Bip01_Spine2" );
		if ( boSpine.IsValid() && IsFinite( boSpine.WorldRotation ) )
		{
			var spRot = boSpine.WorldRotation;
			Vector3 torsoPoleOffset = -spRot.Forward * 12f + (isRight ? -spRot.Up : spRot.Up) * 11f + spRot.Right * 7f;
			poleOffset = torsoPoleOffset * 0.60f + eyePoleOffset * 0.40f;
		}
		Vector3 polePos = s0 + poleOffset;
		Vector3 toPole = polePos - s0;
		Vector3 polePerp = toPole - chord * Vector3.Dot( toPole, chord );
		if ( polePerp.LengthSquared < 1e-4f )
		{
			var fb = -Vector3.Up + (isRight ? Vector3.Right : Vector3.Left) * 0.5f;
			polePerp = fb - chord * Vector3.Dot( fb, chord );
		}
		Vector3 poleDir = polePerp.LengthSquared > 1e-6f ? polePerp.Normal : -Vector3.Up;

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
			s2 = dist >= minReach ? handAnchor : (s1 + (handAnchor - s1).Normal * foreLen);
		}

		Vector3 uDir = (s1 - s0).LengthSquared > 1e-6f ? (s1 - s0).Normal : poleDir;
		Vector3 fDir = (s2 - s1).LengthSquared > 1e-6f ? (s2 - s1).Normal : chord;
		Vector3 zAxis = Vector3.Cross( chord, poleDir );
		zAxis = zAxis.LengthSquared > 1e-6f ? zAxis.Normal : Vector3.Up;
		var rotU = Rotation.LookAt( uDir, zAxis ).Normal;
		var rotF = Rotation.LookAt( fDir, zAxis ).Normal;
		var rotH = IsFinite( targetHand.Rotation ) ? targetHand.Rotation.Normal : rotF;

		var rootTx = smr.WorldTransform.WithScale( 1f );
		void WriteBone( BoneCollection.Bone bone, Transform worldTx )
		{
			var cleanWorld = worldTx.WithScale( 1f );
			if ( visualCache is not null && !string.IsNullOrEmpty( bone.Name ) && IsFinite( cleanWorld.Position ) && IsFinite( cleanWorld.Rotation ) )
			{
				visualCache[bone.Name] = cleanWorld;
				string san = ZBoneUtil.Sanitize( bone.Name );
				if ( !ReferenceEquals( san, bone.Name ) ) visualCache[san] = cleanWorld;
			}
			var loc = rootTx.ToLocal( cleanWorld );
			loc.Scale = Vector3.One;
			if ( IsFinite( loc.Position ) && IsFinite( loc.Rotation ) )
				sm.SetBoneOverride( bone.Index, in loc );
		}

		var txU = new Transform( s0, rotU, 1f );
		var txF = new Transform( s1, rotF, 1f );
		var txH = new Transform( s2, rotH, 1f );
		WriteBone( bUpper, txU );
		WriteBone( bFore, txF );
		WriteBone( bHand, txH );

		// Procedural Ulna/Wrist forearm twist & Elbow halfway bend (matches ZValveBipedRetarget.ApplyArmHelperBones so cuffs never pinch!)
		var bUlna = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_Ulna" );
		var bWrist = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_Wrist" );
		var bElbow = ZBoneUtil.GetBone( mdl, $"ValveBiped.Bip01_{side}_Elbow" );
		if ( bUlna is not null || bWrist is not null )
		{
			var bindHandToFore = (bHand.LocalTransform.Rotation.Inverse * bFore.LocalTransform.Rotation).Normal;
			var qRel = (rotF.Inverse * (rotH * bindHandToFore)).Normal;
			float twistRad = 2f * MathF.Atan2( qRel.x, qRel.w );
			float twistDeg = Math.Clamp( ZMath.NormalizeAngle( twistRad * (180f / MathF.PI) ), -135f, 135f );
			float safeLen = MathF.Max( foreLen, 1f );
			if ( bUlna is not null )
			{
				var relU = bFore.LocalTransform.WithScale( 1f ).ToLocal( bUlna.LocalTransform.WithScale( 1f ) );
				float uFrac = Math.Clamp( relU.Position.x / safeLen, 0.1f, 0.9f );
				var uRot = (rotF * Rotation.FromAxis( Vector3.Forward, twistDeg * 0.5f ) * relU.Rotation).Normal;
				WriteBone( bUlna, new Transform( Vector3.Lerp( s1, s2, uFrac ), uRot, 1f ) );
			}
			if ( bWrist is not null )
			{
				var relW = bFore.LocalTransform.WithScale( 1f ).ToLocal( bWrist.LocalTransform.WithScale( 1f ) );
				float wFrac = Math.Clamp( relW.Position.x / safeLen, 0.5f, 1.0f );
				var wRot = (rotF * Rotation.FromAxis( Vector3.Forward, twistDeg * 0.92f ) * relW.Rotation).Normal;
				WriteBone( bWrist, new Transform( Vector3.Lerp( s1, s2, wFrac ), wRot, 1f ) );
			}
		}
		if ( bElbow is not null )
		{
			var bindUpperToFore = (bUpper.LocalTransform.Rotation.Inverse * bFore.LocalTransform.Rotation).Normal;
			var relE = bUpper.LocalTransform.WithScale( 1f ).ToLocal( bElbow.LocalTransform.WithScale( 1f ) );
			var bendDelta = (bindUpperToFore.Inverse * (rotU.Inverse * rotF)).Normal;
			var halfBend = Rotation.Slerp( Rotation.Identity, bendDelta, 0.5f );
			WriteBone( bElbow, new Transform( s1, (rotU * halfBend * relE.Rotation).Normal, 1f ) );
		}

		// Propagate finger children from txH:
		// 1) Live weapon animation bones with preserved source hand scale & NormalizeTpikBoneName (matches ZValveBipedRetarget!),
		// 2) Named ZFingerPoses preset (pistol_hold / ak_hold / grip_hold) for non-WorldModelFake guns,
		// 3) Natural grip curl fallback when curlGrip is set or preset omits ring/pinky fingers.
		var wepMdl = fingerSource.IsValid() ? fingerSource.Model : null;
		Transform wepHandRaw = global::Transform.Zero;
		Dictionary<string, int> wepBoneByNorm = null;
		bool hasWepFingers = wepMdl is not null && weaponLiveBones is not null;
		if ( hasWepFingers )
		{
			wepBoneByNorm = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
			foreach ( var wb in wepMdl.Bones.AllBones )
			{
				if ( string.IsNullOrEmpty( wb.Name ) ) continue;
				wepBoneByNorm[wb.Name] = wb.Index;
				string wbSan = ZBoneUtil.Sanitize( wb.Name );
				wepBoneByNorm[wbSan] = wb.Index;
				string wbNorm = ZValveBipedRetarget.NormalizeTpikBoneName( wb.Name );
				wepBoneByNorm[wbNorm] = wb.Index;
				wepBoneByNorm[ZBoneUtil.Sanitize( wbNorm )] = wb.Index;
			}
			if ( (wepBoneByNorm.TryGetValue( bHand.Name, out int wHandIdx ) || wepBoneByNorm.TryGetValue( ZBoneUtil.Sanitize( bHand.Name ), out wHandIdx ))
				&& wHandIdx >= 0 && wHandIdx < weaponLiveBones.Length )
			{
				// Keep raw scale on wepHandRaw so ToLocal() divides out FakeScale/ModelScale2 != 1 instead of distorting fingers!
				wepHandRaw = weaponLiveBones[wHandIdx];
				if ( !IsFinite( wepHandRaw.Position ) || !IsFinite( wepHandRaw.Rotation ) || wepHandRaw.Scale.x < 0.001f )
					wepHandRaw = wepHandRaw.WithScale( 1f );
			}
			else
			{
				hasWepFingers = false;
			}
		}

		Dictionary<string, Transform> poseMap = null;
		if ( !hasWepFingers && !string.IsNullOrEmpty( holdPose ) )
		{
			var table = isRight ? ZFingerPoses.Right : ZFingerPoses.Left;
			table.TryGetValue( holdPose, out poseMap );
		}

		void PropagateFingers( BoneCollection.Bone parent, Transform parentWorld )
		{
			foreach ( var ch in parent.Children )
			{
				Transform chWorld;
				if ( hasWepFingers && (wepBoneByNorm.TryGetValue( ch.Name, out int wchIdx ) || wepBoneByNorm.TryGetValue( ZBoneUtil.Sanitize( ch.Name ), out wchIdx ))
					&& wchIdx >= 0 && wchIdx < weaponLiveBones.Length )
				{
					var relToWepHand = wepHandRaw.ToLocal( weaponLiveBones[wchIdx] ).WithScale( 1f );
					chWorld = (IsFinite( relToWepHand.Position ) && IsFinite( relToWepHand.Rotation ))
						? txH.ToWorld( relToWepHand ).WithScale( 1f )
						: parentWorld.ToWorld( parent.LocalTransform.WithScale( 1f ).ToLocal( ch.LocalTransform.WithScale( 1f ) ) ).WithScale( 1f );
				}
				else if ( poseMap is not null && (poseMap.TryGetValue( ch.Name, out var poseRel )
					|| (ch.Name.StartsWith( "ValveBiped_", StringComparison.OrdinalIgnoreCase ) && poseMap.TryGetValue( string.Concat( "ValveBiped.", ch.Name.AsSpan( 11 ) ), out poseRel ))) )
				{
					chWorld = txH.ToWorld( poseRel ).WithScale( 1f );
				}
				else
				{
					var relBind = parent.LocalTransform.WithScale( 1f ).ToLocal( ch.LocalTransform.WithScale( 1f ) );
					bool wantFlex = (curlGrip || poseMap is not null) && ch.Name.Contains( "Finger", StringComparison.OrdinalIgnoreCase );
					if ( wantFlex )
					{
						bool isThumb = ch.Name.Contains( "Finger0", StringComparison.OrdinalIgnoreCase );
						bool isDistal = ch.Name.EndsWith( "2", StringComparison.Ordinal );
						float curlDeg = isThumb ? (curlGrip ? -20f : 0f) : (isDistal ? -28f : -42f);
						if ( MathF.Abs( curlDeg ) > 0.1f )
							relBind.Rotation = (relBind.Rotation * new Angles( 0f, curlDeg, 0f ).ToRotation()).Normal;
					}
					chWorld = parentWorld.ToWorld( relBind ).WithScale( 1f );
				}
				WriteBone( ch, chWorld );
				PropagateFingers( ch, chWorld );
			}
		}
		PropagateFingers( bHand, txH );
	}

	private static bool TryGetTorsoAnchor( SkinnedModelRenderer smr, out Vector3 pos )
	{
		pos = Vector3.Zero;
		if ( !smr.IsValid() || smr.Model is null ) return false;
		var b = ZBoneUtil.GetBone( smr.Model, "ValveBiped.Bip01_Pelvis" )
			?? ZBoneUtil.GetBone( smr.Model, "pelvis" )
			?? ZBoneUtil.GetBone( smr.Model, "ValveBiped.Bip01_Spine2" )
			?? ZBoneUtil.GetBone( smr.Model, "spine_1" );
		if ( b is not null )
		{
			var bo = smr.GetBoneObject( b.Index );
			if ( bo.IsValid() && IsFinite( bo.WorldPosition ) && !(bo.WorldPosition.LengthSquared < 1f && smr.WorldPosition.LengthSquared > 100f) )
			{
				pos = bo.WorldPosition;
				return true;
			}
		}
		if ( IsFinite( smr.WorldPosition ) )
		{
			pos = smr.WorldPosition + Vector3.Up * 24f;
			return true;
		}
		return false;
	}

	/// <summary>
	/// Collapses a bone subtree onto an explicit world anchor (e.g. Neck1 when HeadExploded) at tiny scale
	/// via SetBoneOverride so severed/exploded heads NEVER stretch neck skin toward a drifted Head1 body.
	/// </summary>
	internal static void ShrinkBoneTreeToAnchor( SkinnedModelRenderer smr, string boneName, Transform anchorWorld, float scale = 0.0001f )
	{
		if ( !smr.IsValid() || smr.Model is null || smr.SceneModel is null || string.IsNullOrEmpty( boneName ) ) return;
		if ( !IsFinite( anchorWorld.Position ) || !IsFinite( anchorWorld.Rotation ) ) return;
		var root = ZBoneUtil.GetBone( smr.Model, boneName );
		if ( root is null ) return;

		var local = smr.WorldTransform.WithScale( 1f ).ToLocal( anchorWorld.WithScale( 1f ) );
		local.Scale = scale;
		if ( !IsFinite( local.Position ) || !IsFinite( local.Rotation ) ) return;

		var sm = smr.SceneModel;
		void Rec( BoneCollection.Bone b )
		{
			sm.SetBoneOverride( b.Index, in local );
			foreach ( var ch in b.Children ) Rec( ch );
		}
		Rec( root );
	}

	/// <summary>
	/// Syncs a Source 1 BoneMerge SkinnedModelRenderer child (vest, gasmask, balaclava, hood, bandage, armband)
	/// onto a live ModelPhysics ragdoll's BoneObjects (+ optional visual TPIK overrides) via SceneModel.SetBoneOverride,
	/// propagating unmatched child/jigglebones topologically so ribbons/tails/roots NEVER stretch to standing origin!
	/// </summary>
	internal static void SyncBoneMergeChildToRagdoll(
		SkinnedModelRenderer childSmr,
		SkinnedModelRenderer ragSmr,
		bool shrinkHead,
		Transform? headCollapseWorld = null,
		IReadOnlyDictionary<string, Transform> visualOverrides = null )
	{
		if ( !childSmr.IsValid() || childSmr.Model is null || childSmr.SceneModel is null || !ragSmr.IsValid() ) return;
		int bmBones = childSmr.SceneModel.Model?.BoneCount ?? 0;
		if ( bmBones <= 0 ) return;

		var rootTx = ragSmr.WorldTransform.WithScale( 1f );
		childSmr.WorldTransform = rootTx;

		bool actuallyShrinkHead = shrinkHead && childSmr.RenderType == ModelRenderer.ShadowRenderType.On;
		var headRoot = actuallyShrinkHead
			? (ZBoneUtil.GetBone( childSmr.Model, "ValveBiped.Bip01_Head1" ) ?? ZBoneUtil.GetBone( childSmr.Model, "head" ))
			: null;

		bool IsHeadOrDescendant( BoneCollection.Bone b )
		{
			if ( headRoot is null ) return false;
			for ( var cur = b; cur is not null; cur = cur.Parent )
				if ( cur.Index == headRoot.Index ) return true;
			return false;
		}

		// Two-pass topological propagation: Pass 1 resolves all matched bones (preferring visual TPIK overrides),
		// Pass 2 propagates unmatched jigglebones / extra child bones (headband ribbons, band_team tails, HeadJ, etc.)
		// from their solved parent via bind-local offsets so zero vertices stretch back to standing origin!
		var allBones = childSmr.Model.Bones.AllBones;
		var solvedWorld = new Transform[bmBones];
		var hasSolved = new bool[bmBones];

		foreach ( var bb in allBones )
		{
			if ( bb.Index < 0 || bb.Index >= bmBones || string.IsNullOrEmpty( bb.Name ) ) continue;
			Transform wt;
			if ( actuallyShrinkHead && headCollapseWorld.HasValue && IsHeadOrDescendant( bb ) )
			{
				wt = headCollapseWorld.Value.WithScale( 0.0001f );
			}
			else if ( visualOverrides is not null && (visualOverrides.TryGetValue( bb.Name, out wt ) || visualOverrides.TryGetValue( ZBoneUtil.Sanitize( bb.Name ), out wt )) && IsFinite( wt.Position ) && IsFinite( wt.Rotation ) )
			{
				wt = wt.WithScale( 1f );
				if ( actuallyShrinkHead && IsHeadOrDescendant( bb ) )
					wt = wt.WithScale( 0.0001f );
			}
			else
			{
				var bo = ZBoneUtil.GetBoneObject( ragSmr, bb.Name );
				if ( !bo.IsValid() && bb.Name.StartsWith( "ValveBiped_", StringComparison.OrdinalIgnoreCase ) )
					bo = ragSmr.GetBoneObject( string.Concat( "ValveBiped.", bb.Name.AsSpan( 11 ) ) );
				if ( bo.IsValid() && IsFinite( bo.WorldPosition ) && IsFinite( bo.WorldRotation )
					&& !(bo.WorldPosition.LengthSquared < 1f && rootTx.Position.LengthSquared > 100f) )
				{
					wt = bo.WorldTransform.WithScale( 1f );
				}
				else if ( (ZBoneUtil.TryGetBoneTransform( ragSmr, bb.Name, out wt )
					|| (bb.Name.StartsWith( "ValveBiped_", StringComparison.OrdinalIgnoreCase ) && ragSmr.TryGetBoneTransform( string.Concat( "ValveBiped.", bb.Name.AsSpan( 11 ) ), out wt )))
					&& IsFinite( wt.Position ) && IsFinite( wt.Rotation ) )
				{
					wt = wt.WithScale( 1f );
				}
				else
				{
					continue;
				}
				if ( actuallyShrinkHead && IsHeadOrDescendant( bb ) )
					wt = wt.WithScale( 0.0001f );
			}

			solvedWorld[bb.Index] = wt;
			hasSolved[bb.Index] = true;
			var loc = rootTx.ToLocal( wt );
			loc.Scale = wt.Scale;
			if ( IsFinite( loc.Position ) && IsFinite( loc.Rotation ) )
				childSmr.SceneModel.SetBoneOverride( bb.Index, in loc );
		}

		// Pass 2: propagate unmatched child bones (jigglebones, extra root/head attachments) from solved parent/child
		bool progressed = true;
		for ( int iter = 0; iter < 6 && progressed; iter++ )
		{
			progressed = false;
			foreach ( var bb in allBones )
			{
				if ( bb.Index < 0 || bb.Index >= bmBones || hasSolved[bb.Index] ) continue;
				Transform wt;
				if ( bb.Parent is { } par && par.Index >= 0 && par.Index < bmBones && hasSolved[par.Index] )
				{
					var pTx = solvedWorld[par.Index];
					if ( pTx.Scale.x < 0.05f )
						wt = pTx;
					else
						wt = pTx.WithScale( 1f ).ToWorld( par.LocalTransform.WithScale( 1f ).ToLocal( bb.LocalTransform.WithScale( 1f ) ) ).WithScale( 1f );
					if ( actuallyShrinkHead && IsHeadOrDescendant( bb ) )
						wt = wt.WithScale( 0.0001f );
				}
				else
				{
					// Unmatched root bone (e.g. starglassis "root", gordon_helmet "ValveBiped.Bip01"): derive from first solved child
					BoneCollection.Bone solvedChild = null;
					foreach ( var ch in bb.Children )
					{
						if ( ch.Index >= 0 && ch.Index < bmBones && hasSolved[ch.Index] ) { solvedChild = ch; break; }
					}
					if ( solvedChild is null ) continue;
					var cTx = solvedWorld[solvedChild.Index];
					var cRelRoot = solvedChild.LocalTransform.WithScale( 1f ).ToLocal( bb.LocalTransform.WithScale( 1f ) );
					wt = cTx.Scale.x < 0.05f ? cTx : cTx.WithScale( 1f ).ToWorld( cRelRoot ).WithScale( 1f );
				}

				solvedWorld[bb.Index] = wt;
				hasSolved[bb.Index] = true;
				progressed = true;
				var loc = rootTx.ToLocal( wt );
				loc.Scale = wt.Scale;
				if ( IsFinite( loc.Position ) && IsFinite( loc.Rotation ) )
					childSmr.SceneModel.SetBoneOverride( bb.Index, in loc );
			}
		}
	}

	/// <summary>
	/// Replaces the ModelPhysics neck constraint with a tight anatomical ball-socket anchored at the model's exact
	/// bind-pose Neck1 hinge (preventing +12.9 HU giraffe-neck stretching on both male &amp; female ValveBiped models).
	/// </summary>
	internal static void CreateAnatomicalBrokenNeckJoint(
		ModelPhysics mp,
		Rigidbody headRb,
		Rigidbody spineRb,
		bool isValve,
		ref PhysicsJoint neckJoint )
	{
		if ( !mp.IsValid() || !headRb.IsValid() || !spineRb.IsValid() ) return;
		foreach ( var jt in mp.Joints.ToArray() )
		{
			if ( !jt.Component.IsValid() ) continue;
			if ( jt.Component.GameObject == headRb.GameObject || jt.Component.Body == headRb.GameObject )
			{
				jt.Component.Enabled = false;
				jt.Component.Destroy();
			}
		}

		var hPb = headRb.PhysicsBody;
		var sPb = spineRb.PhysicsBody;
		if ( hPb is null || sPb is null || !IsFinite( sPb.Position ) || !IsFinite( sPb.Rotation ) ) return;

		int headIdx = -1, spineIdx = -1;
		foreach ( var part in mp.Bodies )
		{
			if ( part.Component == headRb ) headIdx = part.Bone;
			else if ( part.Component == spineRb ) spineIdx = part.Bone;
		}
		var mdl = mp.Model;
		BoneCollection.Bone bHead = null, bSpine = null;
		if ( mdl is not null )
		{
			foreach ( var b in mdl.Bones.AllBones )
			{
				if ( b.Index == headIdx ) bHead = b;
				else if ( b.Index == spineIdx ) bSpine = b;
			}
		}
		var bNeck = ZBoneUtil.GetBone( mdl, isValve ? "ValveBiped.Bip01_Neck1" : "neck_0" );

		var sTx = new Transform( sPb.Position, sPb.Rotation.Normal, 1f );
		Vector3 exactHeadPos;
		Vector3 pivot;
		if ( bSpine is not null && bHead is not null )
		{
			var sBind = bSpine.LocalTransform.WithScale( 1f );
			var hBind = bHead.LocalTransform.WithScale( 1f );
			// Preserve exact model bind Spine2->Head1 (~15.39u male) / Spine4->Head1 (~6.76u) without truncating!
			var headRelPos = ClampLen( sBind.ToLocal( hBind ).Position, 22f );
			exactHeadPos = sTx.PointToWorld( headRelPos );
			if ( bNeck is not null )
			{
				var neckRelPos = ClampLen( sBind.ToLocal( bNeck.LocalTransform.WithScale( 1f ) ).Position, headRelPos.Length );
				pivot = sTx.PointToWorld( neckRelPos );
			}
			else
			{
				pivot = sTx.PointToWorld( headRelPos * 0.78f );
			}
		}
		else
		{
			var toHead = hPb.Position - sPb.Position;
			float d = toHead.Length;
			var dir = d > 1e-4f ? (toHead / d) : (isValve ? sPb.Rotation.Forward : Vector3.Up);
			exactHeadPos = sPb.Position + dir * Math.Clamp( d, 4.5f, 6.5f );
			pivot = Vector3.Lerp( sPb.Position, exactHeadPos, 0.55f );
		}

		try
		{
			if ( neckJoint is not null ) { try { neckJoint.Remove(); } catch { } neckJoint = null; }
			if ( IsFinite( exactHeadPos ) )
			{
				hPb.Position = exactHeadPos;
				headRb.WorldPosition = exactHeadPos;
			}
			hPb.Velocity = IsFinite( sPb.Velocity ) ? ClampLen( sPb.Velocity, 1200f ) : Vector3.Zero;
			hPb.AngularVelocity = Vector3.Zero;
			hPb.Sleeping = false;
			if ( IsFinite( pivot ) )
			{
				// Use 2-arg PhysicsPoint.World overload (3-arg CreateBallSocket has a Point2.LocalPosition sign-flip bug in s&box 26.12!)
				var bs = PhysicsJoint.CreateBallSocket(
					PhysicsPoint.World( hPb, pivot ),
					PhysicsPoint.World( sPb, pivot ) );
				if ( bs is not null )
				{
					bs.Collisions = false;
					bs.SwingLimit = 55f;
					bs.Friction = 0.08f;
					neckJoint = bs;
				}
			}
		}
		catch { }
	}

	/// <summary>
	/// Collapses a bone subtree IN PLACE at the root bone's live world position (Scale = 0.001f) via SetBoneOverride.
	/// Guards against Frame-0 uninitialized (0,0,0) BoneObjects and dislocated limbs so skin vertices
	/// never stretch back to world origin or across the map!
	/// </summary>
	internal static void ShrinkBoneTreeInPlace( SkinnedModelRenderer smr, string boneName )
	{
		if ( !smr.IsValid() || smr.Model is null || smr.SceneModel is null || string.IsNullOrEmpty( boneName ) ) return;
		var root = ZBoneUtil.GetBone( smr.Model, boneName );
		if ( root is null ) return;

		var bo = smr.GetBoneObject( root.Index );
		Transform anchorWorld;
		if ( bo.IsValid() && IsFinite( bo.WorldPosition ) && IsFinite( bo.WorldRotation )
			&& !(bo.WorldPosition.LengthSquared < 1f && smr.WorldPosition.LengthSquared > 100f) )
		{
			anchorWorld = bo.WorldTransform;
		}
		else if ( ZBoneUtil.TryGetBoneTransform( smr, root.Name, out var bt ) && IsFinite( bt.Position ) && IsFinite( bt.Rotation )
			&& !(bt.Position.LengthSquared < 1f && smr.WorldPosition.LengthSquared > 100f) )
		{
			anchorWorld = bt;
		}
		else
		{
			return;
		}

		if ( TryGetTorsoAnchor( smr, out var torsoPos ) && anchorWorld.Position.DistanceSquared( torsoPos ) > 68f * 68f )
			return;

		var local = smr.WorldTransform.WithScale( 1f ).ToLocal( anchorWorld.WithScale( 1f ) );
		local.Scale = 0.001f;
		if ( !IsFinite( local.Position ) || !IsFinite( local.Rotation ) ) return;

		var sm = smr.SceneModel;
		void Rec( BoneCollection.Bone b )
		{
			sm.SetBoneOverride( b.Index, in local );
			foreach ( var ch in b.Children ) Rec( ch );
		}
		Rec( root );
	}

	private static void SetFingerCurl( SkinnedModelRenderer smr, string[] names, int startIdx, float yawDeg )
	{
		var mdl = smr.Model;
		if ( mdl is null ) return;
		var deltaRot = MathF.Abs( yawDeg ) > 0.01f ? new Angles( 0f, yawDeg, 0f ).ToRotation() : Rotation.Identity;
		for ( int i = startIdx; i < names.Length; i++ )
		{
			var bone = ZBoneUtil.GetBone( mdl, names[i] );
			if ( bone is null ) continue;
			var bo = smr.GetBoneObject( bone.Index );
			if ( !bo.IsValid() ) continue;
			// Bone.LocalTransform is model-space (relative to root), so convert into parent-bone space first!
			var parentLocalRot = bone.Parent is not null
				? bone.Parent.LocalTransform.ToLocal( bone.LocalTransform ).Rotation
				: bone.LocalTransform.Rotation;
			bo.LocalRotation = parentLocalRot * deltaRot;
		}
	}

	private void SetRagdollCollisionTags( bool fast )
	{
		if ( !RagdollObject.IsValid() ) return;
		string addTag = fast ? "ragdoll_fast" : "ragdoll_pass";
		string remTag = fast ? "ragdoll_pass" : "ragdoll_fast";
		RagdollObject.Tags.Remove( remTag );
		RagdollObject.Tags.Add( addTag );
		if ( RagdollPhysics.IsValid() )
		{
			foreach ( var part in RagdollPhysics.Bodies )
			{
				if ( !part.Component.IsValid() ) continue;
				part.Component.Tags.Remove( remTag );
				part.Component.Tags.Add( addTag );
			}
		}
	}

	protected override void OnFixedUpdate()
	{
		Server_OnFixedUpdate();
	}
	private static Rotation RotateAroundWorld( Rotation r, Vector3 axis, float deg )
	{
		if ( !float.IsFinite( deg ) || MathF.Abs( deg ) < 1e-4f || !IsFinite( axis ) || axis.LengthSquared < 1e-8f ) return r;
		return Rotation.FromAxis( axis.Normal, deg ) * r;
	}

	internal static Vector3 ClampLen( Vector3 v, float maxLen )
	{
		if ( maxLen <= 0f || !IsFinite( v ) ) return Vector3.Zero;
		float sq = v.LengthSquared;
		if ( !float.IsFinite( sq ) ) return Vector3.Zero;
		if ( sq > maxLen * maxLen ) return v * (maxLen / MathF.Sqrt( sq ));
		return v;
	}

	internal static bool IsFinite( Vector3 v )
		=> float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

	internal static bool IsFinite( Rotation r )
		=> float.IsFinite( r.x ) && float.IsFinite( r.y ) && float.IsFinite( r.z ) && float.IsFinite( r.w );

	public PhysicsBody GetBonePhysicsBody( string boneName ) => GetBoneBody( boneName )?.PhysicsBody;

	public Rigidbody GetBoneBody( string boneName )
	{
		if ( !RagdollPhysics.IsValid() || RagdollPhysics.Model is null || string.IsNullOrEmpty( boneName ) ) return null;
		var vb = ZValveBipedRetarget.ToValveBoneName( boneName );
		var bone = ZBoneUtil.GetBone( RagdollPhysics.Model, vb ) ?? ZBoneUtil.GetBone( RagdollPhysics.Model, boneName );
		if ( bone is null ) return null;
		foreach ( var part in RagdollPhysics.Bodies )
			if ( part.Bone == bone.Index && part.Component.IsValid() ) return part.Component;
		return null;
	}

	public Vector3 GetPelvisPosition()
	{
		var rb = GetBoneBody( "pelvis" );
		if ( rb.IsValid() && IsFinite( rb.WorldPosition ) ) return rb.WorldPosition;
		if ( RagdollRenderer.IsValid() )
		{
			var pbo = ZBoneUtil.GetBoneObject( RagdollRenderer, "ValveBiped.Bip01_Pelvis" ) ?? ZBoneUtil.GetBoneObject( RagdollRenderer, "pelvis" );
			if ( pbo.IsValid() && IsFinite( pbo.WorldPosition ) ) return pbo.WorldPosition;
		}
		if ( SyncedPelvisPos != Vector3.Zero && IsFinite( SyncedPelvisPos ) ) return SyncedPelvisPos;
		if ( RagdollObject.IsValid() && IsFinite( RagdollObject.WorldPosition ) ) return RagdollObject.WorldPosition;
		return WorldPosition;
	}

	public Vector3 GetPelvisVelocity()
	{
		var rb = GetBoneBody( "pelvis" );
		return (rb.IsValid() && IsFinite( rb.Velocity )) ? rb.Velocity : Vector3.Zero;
	}

	public Transform GetHeadTransform()
	{
		if ( RagdollRenderer.IsValid() )
		{
			// Always read live bone GameObject FIRST so visual 1P head-shrinking (SetBoneOverride) NEVER corrupts 1P camera!
			// Exact ValveBiped Head1 axes: fwd=UP, right=FORWARD(+X_char)
			var vbo = ZBoneUtil.GetBoneObject( RagdollRenderer, "ValveBiped.Bip01_Head1" );
			if ( vbo.IsValid() && IsFinite( vbo.WorldPosition ) && IsFinite( vbo.WorldRotation ) )
				return new Transform( vbo.WorldPosition, Rotation.LookAt( vbo.WorldRotation.Right, vbo.WorldRotation.Forward ) );
			var hbo = ZBoneUtil.GetBoneObject( RagdollRenderer, "head" );
			if ( hbo.IsValid() && IsFinite( hbo.WorldPosition ) && IsFinite( hbo.WorldRotation ) )
				return new Transform( hbo.WorldPosition, Rotation.LookAt( hbo.WorldRotation.Up, hbo.WorldRotation.Forward ) );
			if ( ZBoneUtil.TryGetBoneTransform( RagdollRenderer, "ValveBiped.Bip01_Head1", out var vt ) && IsFinite( vt.Position ) && IsFinite( vt.Rotation ) )
				return new Transform( vt.Position, Rotation.LookAt( vt.Rotation.Right, vt.Rotation.Forward ) );
			if ( ZBoneUtil.TryGetBoneTransform( RagdollRenderer, "head", out var tx ) && IsFinite( tx.Position ) && IsFinite( tx.Rotation ) )
				return new Transform( tx.Position, Rotation.LookAt( tx.Rotation.Up, tx.Rotation.Forward ) );
		}
		var fallbackPos = (SyncedHeadPos != Vector3.Zero && IsFinite( SyncedHeadPos )) ? SyncedHeadPos : WorldPosition + Vector3.Up * 16f;
		var fallbackRot = IsFinite( SyncedHeadRot ) ? SyncedHeadRot : Rotation.Identity;
		return new Transform( fallbackPos, fallbackRot );
	}

	private void UpdateSyncedTransforms()
	{
		var p = GetPelvisPosition();
		if ( IsFinite( p ) ) SyncedPelvisPos = p;
		var h = GetHeadTransform();
		if ( IsFinite( h.Position ) ) SyncedHeadPos = h.Position;
		if ( IsFinite( h.Rotation ) ) SyncedHeadRot = h.Rotation;
	}
}

/// <summary>
/// Attached to a living player's FakeRagdoll GameObject so bullets, melee, explosions, and pulse checks
/// route straight to the owner, and remote clients reconstruct Source 1 citizen submaterial overrides.
/// </summary>
public sealed partial class ZRagdollBridge : Component, Component.IDamageable
{
	private ZPlayer _ownerPlayer;
	[Sync( SyncFlags.FromHost )] public Guid OwnerPlayerId { get; set; }

	public ZPlayer OwnerPlayer
	{
		get
		{
			if ( !_ownerPlayer.IsValid() && OwnerPlayerId != Guid.Empty && Scene.IsValid() )
				_ownerPlayer = Scene.Directory.FindByGuid( OwnerPlayerId )?.GetComponent<ZPlayer>();
			return _ownerPlayer;
		}
		set => _ownerPlayer = value;
	}

	[Sync( SyncFlags.FromHost )] public string CitizenModelKey { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string JacketKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string PantsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public string BootsKey { get; set; } = "normal";
	[Sync( SyncFlags.FromHost )] public int FacemapIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public int GloveIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public ZPlayerClassId PlayerClass { get; set; }
	[Sync( SyncFlags.FromHost )] public int SlugcatVariant { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Disguised { get; set; }
	[Sync( SyncFlags.FromHost )] public Color PlayerColor { get; set; } = new Color( 0.72f, 0.12f, 0.12f );

	public void CopyAppearanceFrom( ZPlayer ply )
	{
		if ( !ply.IsValid() ) return;
		CitizenModelKey = ply.CitizenModelKey;
		JacketKey = ply.JacketKey;
		PantsKey = ply.PantsKey;
		BootsKey = ply.BootsKey;
		FacemapIndex = ply.FacemapIndex;
		GloveIndex = ply.GloveIndex;
		PlayerClass = ply.PlayerClass;
		SlugcatVariant = ply.SlugcatVariant;
		Disguised = ply.DisguisedAsTraitor;
		PlayerColor = ply.PlayerData.IsValid() ? ply.PlayerData.PlayerColor : new Color( 0.72f, 0.12f, 0.12f );
	}

	private SkinnedModelRenderer _cachedSmr;
	private Model _appliedModel;
	private int _appliedGModGen = -1;
	private string _appliedCitizenKey;
	private string _appliedJacketKey;
	private string _appliedPantsKey;
	private string _appliedBootsKey;
	private int _appliedFacemap = -1;
	private int _appliedGloves = -1;
	private ZPlayerClassId _appliedClass = (ZPlayerClassId)(-1);
	private int _appliedSlugVar = -1;
	private bool _appliedDisguised;
	private Color _appliedPlayerColor;
	private bool _materialsApplied;
	private int _matRetryCount;
	private float _nextMatRetryAt;
	private bool _fallbackModelRequested;

	private void TryApplyRemoteAppearance()
	{
		if ( Networking.IsHost || Application.IsDedicatedServer ) return;
		var smr = _cachedSmr.IsValid() ? _cachedSmr : (_cachedSmr = GetComponent<SkinnedModelRenderer>());
		if ( !smr.IsValid() ) return;

		// Prefer synced bridge fields; fall back to OwnerPlayer if bridge fields haven't arrived yet
		var owner = OwnerPlayer;
		string ck = !string.IsNullOrEmpty( CitizenModelKey ) ? CitizenModelKey : (owner.IsValid() ? owner.CitizenModelKey : "");
		string jk = !string.IsNullOrEmpty( JacketKey ) ? JacketKey : (owner.IsValid() ? owner.JacketKey : "normal");
		string pk = !string.IsNullOrEmpty( PantsKey ) ? PantsKey : (owner.IsValid() ? owner.PantsKey : "normal");
		string bk = !string.IsNullOrEmpty( BootsKey ) ? BootsKey : (owner.IsValid() ? owner.BootsKey : "normal");
		int fm = FacemapIndex;
		int gl = GloveIndex;
		var cls = PlayerClass;
		int sv = SlugcatVariant;
		bool disg = Disguised;
		Color pcol = owner.IsValid() && owner.PlayerData.IsValid() ? owner.PlayerData.PlayerColor : PlayerColor;

		// If Host spawned a GMod Workshop model this client doesn't have mounted, swap cleanly to a local fallback
		if ( (smr.Model is null || smr.Model.IsError) && ZGModContent.IsInitialized && !_fallbackModelRequested )
		{
			_fallbackModelRequested = true;
			var (canonical, _, isFem) = ZPlayer.ResolvePlayerModelPath( cls, sv, ck, disg );
			string resolved = (ZGModContent.IsGModMounted || ZGModContent.IsCssMounted || ZGModContent.IsHl2Mounted)
				? ZPlayer.ResolveFallbackValveModelPath( canonical, isFem )
				: null;
			if ( !string.IsNullOrEmpty( resolved ) )
			{
				var mdl = ZGModContent.GetModelOrFallback( resolved, ZModels.Human, loaded =>
				{
					if ( smr.IsValid() && loaded is not null )
					{
						smr.Model = loaded;
						_materialsApplied = false;
						_nextMatRetryAt = 0f;
					}
				}, out bool ok );
				if ( ok && mdl is not null ) smr.Model = mdl;
			}
			else
			{
				smr.Model = Model.Load( ZModels.Human );
			}
		}

		if ( smr.Model is null || smr.Model.IsError ) return;

		bool dirty = _appliedModel != smr.Model
			|| _appliedGModGen != ZGModContent.IndexGeneration
			|| !string.Equals( _appliedCitizenKey, ck, StringComparison.Ordinal )
			|| !string.Equals( _appliedJacketKey, jk, StringComparison.Ordinal )
			|| !string.Equals( _appliedPantsKey, pk, StringComparison.Ordinal )
			|| !string.Equals( _appliedBootsKey, bk, StringComparison.Ordinal )
			|| _appliedFacemap != fm
			|| _appliedGloves != gl
			|| _appliedClass != cls
			|| _appliedSlugVar != sv
			|| _appliedDisguised != disg
			|| _appliedPlayerColor != pcol;

		if ( !dirty && (_materialsApplied || _matRetryCount >= 16 || Time.Now < _nextMatRetryAt) )
			return;

		if ( dirty )
		{
			_appliedModel = smr.Model;
			_appliedGModGen = ZGModContent.IndexGeneration;
			_appliedCitizenKey = ck;
			_appliedJacketKey = jk;
			_appliedPantsKey = pk;
			_appliedBootsKey = bk;
			_appliedFacemap = fm;
			_appliedGloves = gl;
			_appliedClass = cls;
			_appliedSlugVar = sv;
			_appliedDisguised = disg;
			_appliedPlayerColor = pcol;
			_matRetryCount = 0;
		}

		if ( cls == ZPlayerClassId.Slugcat || !string.IsNullOrEmpty( ck ) )
		{
			var (_, isClass, _) = ZPlayer.ResolvePlayerModelPath( cls, sv, ck, disg );
			_materialsApplied = ZPlayer.ApplyCitizenMaterials( smr, ck, jk, pk, bk, fm, gl, isClass, cls, sv, pcol );
			if ( !_materialsApplied )
			{
				_matRetryCount++;
				_nextMatRetryAt = Time.Now + 0.25f;
			}
		}
		else
		{
			_materialsApplied = true;
		}
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost ) return;
		TryApplyRemoteAppearance();
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost ) return;
		TryApplyRemoteAppearance();
	}

	public void OnDamage( in DamageInfo damage )
	{
		Server_OnDamage( in damage );
	}
}
