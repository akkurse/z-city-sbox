namespace ZCity;

public sealed partial class ZWeaponController
{
	private readonly ZAnimPlayer _anim = new();
	private GameObject _exchangeGo;
	private ModelRenderer _exchangeMr;

	private ZWeaponExact _curExact;
	private ZWeaponExact _rigExact;
	private bool _usingExactFake;
	private bool _usingExactReal;
	private bool _usingExactWorld;
	private string _loadedResolvedPath = "";
	private string _boundAnimWeaponId = "";

	// Reload timeline state (exact sh_reload.lua part = 1.15 - (time2 - now)/dur)
	[Sync( SyncFlags.FromHost )] public float ReloadDuration { get; set; } = 2f;
	[Sync( SyncFlags.FromHost )] public bool ReloadWasEmpty { get; set; }
	[Sync( SyncFlags.FromHost )] public float InspectUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float ShootgunReloadUntil { get; set; }
	private readonly HashSet<int> _firedReloadSounds = new();
	private readonly HashSet<int> _firedReloadEvents = new();
	private readonly HashSet<int> _firedAnimEvents = new();
	private string _lastAnimEventSeq = "";
	private float _lastAnimEventEndTime = -1f;
	private string _lastPlayedAnimKey = "";
	private bool _wasReloadingLocal;
	private bool _magDroppedThisReload;
	private bool _noIdleTriggered;
	private float _shootAnimVal;
	private readonly List<(float At, string Bone, bool Hidden)> _pendingBoneRestores = new();
	private int _drumSpinTarget;
	private float _drumSpinAng;
	private float _lastDrumShotTime = -10f;
	private Vector3 _hammerWepPos = new( -2f, 4.5f, -11f );
	private Angles _hammerWepAng = new( 14f, -90f, 90f );

	// Deferred melee contact-apex stop-at-impact + heavy two-stage pullback (exact weapon_melee.lua:1201-1244; #522/#529)
	private bool _pendingMeleeHitstop;
	private float _pendingMeleeHitstopCycle;
	private float _pendingMeleeHitstopDur;
	private bool _pendingMeleeHitstopHard;
	private bool _meleeHitstopAppliedForSwing;
	private bool _meleeHardHitAppliedForSwing;
	private static readonly Dictionary<string, float> MeleeContactApexCache = new( StringComparer.OrdinalIgnoreCase );

	// FakeViewBobBone delta tracker (sh_worldmodel.lua:353-375)
	private Angles _oldViewBobAng;
	private bool _hasOldViewBob;
	private string _lastViewBobSeq = "";

	// Grenade bone visibility (weapon_hg_grenade_tpik.lua)
	[Sync( SyncFlags.FromHost )] public bool GrenadeShowPin { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool GrenadeShowSpoon { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool GrenadeShowBody { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool GrenadeReady { get; set; }
	[Sync( SyncFlags.FromHost )] public bool GrenadeLowThrow { get; set; }
	[Sync( SyncFlags.FromHost )] public float GrenadePinReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] public bool GrenadeSpoonReleased { get; set; }

	// Pooled dropped magazines
	private static readonly Queue<GameObject> ActiveMags = new();
	private const int MaxMags = 16;

	// Holstered stowed weapon renderers (NetworkMode.Never)
	private sealed class HolsteredEntry
	{
		public GameObject Go;
		public SkinnedModelRenderer Smr;
		public ZWeaponExact HolsterEx;
		public ZWeaponExact RigEx;
		public ZGModWeaponAsset Asset;
		public string ModelPath;
		public float Scale;
		public Angles Sway;
		public bool IsFakeModel;
		public bool IsSubstituted;
		public bool PoseApplied;
		public float HolsterLerpStart;
		public float HolsterLerpDur;
		public Vector3 HolsterStartPos;
		public Angles HolsterStartAng;
	}
	private readonly Dictionary<string, HolsteredEntry> _holstered = new();
	private readonly HashSet<string> _holsterWantBuf = new();
	private readonly List<string> _holsterRemBuf = new();
	private int _lastHolsterInvRev = -1;
	private string _lastHolsterActiveId = "";
	private bool _lastHolsterHideAll = true;
	private float _lastHolsterSwayTime = -1f;

	// ZManip left-hand overlay state (cl_zmanip.lua)
	private ZAnimBank _zmanipBank;
	private ZAnimBank.Sequence _zmanipSeq;
	private float _zmanipStart;
	private float _zmanipDur = 1f;
	private float _zmanipEndTime;
	private float _zmanipNextFoley;
	private bool _zmanipReverse;
	private Vector3 _zmanipPosAdjust;
	private float _zmanipPitchMin = -89f;
	private float _zmanipPitchMax = 89f;
	private Angles _zmanipOldHandAng;
	private bool _hasZManipOldAng;
	private Vector3[] _zmanipLocalPos = [];
	private Rotation[] _zmanipLocalRot = [];
	private Vector3[] _zmanipModelPos = [];
	private Rotation[] _zmanipModelRot = [];

	public ZAnimPlayer AnimPlayer => _anim;
	public bool IsUsingExactFake => _usingExactFake;
	public bool IsUsingExactReal => _usingExactReal;
	public bool IsUsingExactWorld => _usingExactWorld;
	public ZWeaponExact RigExact => _rigExact;
	public ZWeaponExact CurExact => _curExact;
	public bool IsInspecting => Networking.IsHost ? InspectUntil > Time.Now : (SyncedInspecting && _localInspectUntil > Time.Now);
	public float ShootAnimValue => _shootAnimVal;

	private static string NormalizeModelPathForMatch( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return "";
		string p = path.Replace( '\\', '/' ).ToLowerInvariant();
		if ( p.EndsWith( ".vmdl_c", StringComparison.Ordinal ) ) p = p[..^7];
		else if ( p.EndsWith( ".vmdl", StringComparison.Ordinal ) ) p = p[..^5];
		if ( p.EndsWith( ".mdl", StringComparison.Ordinal ) ) p = p[..^4];
		return p;
	}

	private static ZWeaponExact ResolveRigExact( string weaponId, string loadedModelPath, out bool isExactFake, out bool isExactReal, out bool isExactWorld )
	{
		isExactFake = false;
		isExactReal = false;
		isExactWorld = false;
		ZWeaponExactData.TryGet( weaponId, out var ex );
		string lp = NormalizeModelPathForMatch( loadedModelPath );
		if ( ex is not null )
		{
			if ( !string.IsNullOrEmpty( ex.WorldModelFake ) )
			{
				string fk = NormalizeModelPathForMatch( ex.WorldModelFake );
				if ( !string.IsNullOrEmpty( fk ) && lp.Contains( fk, StringComparison.Ordinal ) )
				{
					isExactFake = true;
					return ex;
				}
			}
			if ( !string.IsNullOrEmpty( ex.WorldModelReal ) )
			{
				string rk = NormalizeModelPathForMatch( ex.WorldModelReal );
				if ( !string.IsNullOrEmpty( rk ) && lp.Contains( rk, StringComparison.Ordinal ) )
				{
					isExactReal = true;
					return ex;
				}
			}
		}
		// Borrow exact rig for known fallback models when s&box rejects c_ur_ak / c_ud_m16
		if ( lp.EndsWith( "/c_akm_bw", StringComparison.Ordinal ) && ZWeaponExactData.TryGet( "weapon_akmwreked", out var akRig ) )
		{
			isExactFake = true;
			return akRig;
		}
		if ( lp.EndsWith( "/v_416c", StringComparison.Ordinal ) && ZWeaponExactData.TryGet( "weapon_hk416", out var hkRig ) )
		{
			isExactFake = true;
			return hkRig;
		}
		if ( lp.EndsWith( "/c_sr25_eft", StringComparison.Ordinal ) && ZWeaponExactData.TryGet( "weapon_sr25", out var srRig ) )
		{
			isExactFake = true;
			return srRig;
		}
		// Match non-WorldModelFake homigrad_base firearms whose exact WorldModel is loaded
		if ( ex is not null && !string.IsNullOrEmpty( ex.WorldModel ) )
		{
			string wk = NormalizeModelPathForMatch( ex.WorldModel );
			if ( !string.IsNullOrEmpty( wk ) && lp.Contains( wk, StringComparison.Ordinal ) && ex.HasZoomPos )
			{
				isExactWorld = true;
				return ex;
			}
		}
		// Search if any ZWeaponExact uses this exact model
		if ( !string.IsNullOrEmpty( lp ) )
		{
			int mi = lp.IndexOf( "models/", StringComparison.Ordinal );
			string rel = mi >= 0 ? lp[mi..] : lp;
			foreach ( var kv in ZWeaponExactData.ById )
			{
				if ( !string.IsNullOrEmpty( kv.Value.WorldModelFake )
					&& NormalizeModelPathForMatch( kv.Value.WorldModelFake ).Equals( rel, StringComparison.Ordinal ) )
				{
					isExactFake = true;
					return kv.Value;
				}
			}
		}
		return ex;
	}

	private static string RemapSubstitutedBoneForPath( string resolvedPath, bool isSubstituted, string boneKey )
	{
		if ( !isSubstituted || string.IsNullOrEmpty( boneKey ) ) return boneKey;
		string lp = NormalizeModelPathForMatch( resolvedPath );
		if ( lp.EndsWith( "/v_416c", StringComparison.Ordinal ) )
		{
			return boneKey switch
			{
				"52" => "71",
				"55" => "72",
				"53" or "54" => "73",
				_ => boneKey
			};
		}
		if ( lp.EndsWith( "/c_akm_bw", StringComparison.Ordinal ) )
		{
			return boneKey switch
			{
				"55" or "57" => "40",
				"56" or "58" => "41",
				_ => boneKey
			};
		}
		return boneKey;
	}

	private string RemapSubstitutedBone( string boneKey )
		=> RemapSubstitutedBoneForPath( _loadedResolvedPath, _isSubstitutedModel, boneKey );

	private void ReapplyStaticBoneHides()
	{
		if ( _anim.Bank is null ) return;
		if ( _rigExact?.HiddenBones is { Length: > 0 } hb )
			foreach ( var b in hb ) _anim.SetBoneHidden( RemapSubstitutedBone( b ), true );
		if ( _rigExact is { MagIndex: >= 0 } )
			_anim.SetBoneHidden( RemapSubstitutedBone( _rigExact.MagIndex.ToString() ), true );
		if ( !_isSubstitutedModel && !string.IsNullOrEmpty( _curAsset?.HideBone ) )
			_anim.SetBoneHidden( _curAsset.HideBone, true );
	}

	private bool PlayIdleExact( float blend = 0.08f )
	{
		if ( _anim.Bank is null ) return false;
		_pendingMeleeHitstop = false;
		_meleeHitstopAppliedForSwing = false;
		_meleeHardHitAppliedForSwing = false;
		string wid = _boundAnimWeaponId;
		if ( wid == "weapon_ducttape" )
		{
			// Exact weapon_ducttape.lua:139: hold 'start' frozen at frame 0 when idle so left arm doesn't wave nonstop (#454 #4)
			_lastPlayedAnimKey = "idle";
			_noIdleTriggered = true;
			if ( _anim.Play( "start", 0f, false, false, 0f, 0f ) )
			{
				_anim.PauseUntil = Time.Now + 10f;
				return true;
			}
		}
		if ( wid == "weapon_hg_extinguisher" && (Player?.Inventory?.ActiveItem?.ModeFlag ?? 0) != 0 )
		{
			_lastPlayedAnimKey = "idle";
			_noIdleTriggered = false;
			if ( _anim.Play( "HoseIdle", 0f, true, false, blend ) )
				return true;
		}
		if ( wid is "weapon_hg_slam" or "weapon_hg_motiontracker" )
		{
			_lastPlayedAnimKey = "idle";
			_noIdleTriggered = false;
			if ( _anim.Play( "tripmine_idle", 0f, true, false, blend ) )
				return true;
		}

		bool loop = !(_rigExact?.NoIdleLoop ?? false);
		_lastPlayedAnimKey = "idle";
		_noIdleTriggered = !loop;

		if ( _rigExact?.AnimList is not null && _rigExact.AnimList.TryGetValue( "idle", out var n ) )
		{
			// On TFA/INS2 rigs (e.g. c_akm_bw), "idle" is an A-pose stub while "base_idle" is the real held pose.
			if ( n.Equals( "idle", StringComparison.OrdinalIgnoreCase ) && _anim.Bank.SeqByName.TryGetValue( "base_idle", out var bi ) )
				return _anim.Play( bi, 0f, loop, false, blend );
			if ( _anim.Play( n, 0f, loop, false, blend ) )
				return true;
		}
		var s = _anim.Bank.FindFirstMatching( "base_idle", "idle", "idle01", "idle1", "anim_idle", "idle_empty", "ref" )
			?? (_anim.Bank.Sequences.Length > 0 ? _anim.Bank.Sequences[0] : null);
		return s is not null && _anim.Play( s, 0f, loop, false, blend );
	}

	private void BindWeaponAnimations( Model mdl, string sourcePath, ZWeaponDef def, ZWeaponItem item )
	{
		if ( _exchangeGo.IsValid() ) _exchangeGo.Destroy();
		_exchangeGo = null;
		_exchangeMr = null;
		_hasOldViewBob = false;
		_lastViewBobSeq = "";
		_firedAnimEvents.Clear();
		_lastAnimEventSeq = "";
		_lastAnimEventEndTime = -1f;
		_lastPlayedAnimKey = "";
		_noIdleTriggered = false;
		_wasReloadingLocal = false;
		_magDroppedThisReload = false;
		_appliedGripBgSig = "";
		_hasDesiredTransform = false;
		_lerpCloseAnim = 0f;
		_wallTuck = 0f;
		_addPos = Vector3.Zero;
		_addAng = Angles.Zero;
		_addPos2 = Vector3.Zero;
		_addAng2 = Angles.Zero;
		_meleeAddPosLerp = Vector3.Zero;
		_meleeAddAngLerp = Angles.Zero;
		_meleeImpactPos = Vector3.Zero;
		_meleeImpactAng = Angles.Zero;
		_pendingMeleeHitstop = false;
		_pendingMeleeHitstopCycle = 0f;
		_pendingMeleeHitstopDur = 0f;
		_pendingMeleeHitstopHard = false;
		_meleeHitstopAppliedForSwing = false;
		_meleeHardHitAppliedForSwing = false;

		string wid = def?.Id ?? "";
		_boundAnimWeaponId = wid;
		bool hammerClaw = wid == "weapon_hammer" && (item?.ModeFlag ?? 0) != 0;
		_hammerWepPos = hammerClaw ? new Vector3( 0.7f, -0.5f, -12f ) : new Vector3( -2f, 4.5f, -11f );
		_hammerWepAng = hammerClaw ? new Angles( -15f, 90f, 96f ) : new Angles( 14f, -90f, 90f );
		ZWeaponExactData.TryGet( wid, out _curExact );
		_rigExact = ResolveRigExact( wid, sourcePath ?? mdl?.ResourcePath, out _usingExactFake, out _usingExactReal, out _usingExactWorld );

		if ( _wepRenderer.IsValid() && _wepRenderer.SceneModel is not null )
		{
			_wepRenderer.SceneModel.ClearBoneOverrides();
			_wepRenderer.SceneModel.RenderingEnabled = true;
		}
		bool bound = _anim.Bind( mdl, sourcePath );
		_anim.ClearBoneOverrides();

		if ( _wepRenderer.IsValid() && mdl is not null )
		{
			if ( _usingExactFake || !string.IsNullOrEmpty( _rigExact?.FakeBodyGroups ) )
				ZGModContent.ResetBodyGroups( _wepRenderer );
			var bg = !string.IsNullOrEmpty( _rigExact?.FakeBodyGroups )
				? _rigExact.FakeBodyGroups
				: (_isSubstitutedModel ? null : _curAsset?.BodyGroups);
			if ( !string.IsNullOrEmpty( bg ) ) ZGModContent.ApplyBodyGroups( _wepRenderer, bg );
			if ( !_isSubstitutedModel && Player?.Inventory?.ActiveGripId == "grip_akdong" && wid is "weapon_ak74" or "weapon_rpk" )
				ZGModContent.ApplyBodyGroups( _wepRenderer, wid == "weapon_ak74" ? "02900080302" : "02300051022" );
			ReapplyStaticBoneHides();
		}

		// Preload all reload/event/deploy sounds for _rigExact (fixes cold-cache silence on substituted rigs like v_416c/c_akm_bw, #183/#234)
		PreloadRigSounds( _rigExact );
		if ( _curExact is not null && _curExact != _rigExact )
			PreloadRigSounds( _curExact );

		// Spawn WorldModelExchange prop (custom knives / TPIK items attached to BaseBone)
		if ( _usingExactReal && !string.IsNullOrEmpty( _curExact?.WorldModelExchange ) && _wepModelGo.IsValid() )
		{
			string exPath = ZGModContent.ResolvePath( "mount://gmod/" + _curExact.WorldModelExchange + ".vmdl" )
				?? ZGModContent.ResolvePath( "mount://hl2/" + _curExact.WorldModelExchange + ".vmdl" )
				?? ZGModContent.ResolvePath( "mount://css/" + _curExact.WorldModelExchange + ".vmdl" );
			if ( !string.IsNullOrEmpty( exPath ) )
			{
				var exGo = new GameObject( true, $"WepEx_{wid}" ) { Parent = _wepModelGo, NetworkMode = NetworkMode.Never };
				exGo.Tags.Add( "weapon" );
				if ( Player?.IsLocalHuman == true ) exGo.Tags.Add( "localweapon" );
				var exMr = exGo.AddComponent<ModelRenderer>();
				exMr.RenderType = ModelRenderer.ShadowRenderType.On;
				_exchangeGo = exGo;
				_exchangeMr = exMr;
				float parentSc = _rigExact?.ModelScale2 > 0.05f ? _rigExact.ModelScale2 : 1f;
				float exSc = _curExact.ModelScale > 0.05f ? _curExact.ModelScale : 1f;
				exGo.LocalScale = exSc / parentSc;
				var em = ZGModContent.GetModelOrFallback( exPath, null, l =>
				{
					if ( exGo.IsValid() && exMr.IsValid() )
					{
						exMr.Model = l;
						if ( exPath.Contains( "tfa_nmrih/w_me_", StringComparison.OrdinalIgnoreCase ) )
							exMr.SetBodyGroup( "maglite", 0 );
						ZGModContent.FixMissingMaterials( exMr, false, isWeapon: true );
						exGo.WorldScale = exSc;
						if ( _wepRenderer.IsValid() && _wepRenderer.SceneModel is not null && _exchangeGo == exGo )
							_wepRenderer.SceneModel.RenderingEnabled = false;
					}
				}, out bool ok );
				if ( ok && em is not null )
				{
					exMr.Model = em;
					if ( exPath.Contains( "tfa_nmrih/w_me_", StringComparison.OrdinalIgnoreCase ) )
						exMr.SetBodyGroup( "maglite", 0 );
					ZGModContent.FixMissingMaterials( exMr, false, isWeapon: true );
					if ( _wepRenderer.IsValid() && _wepRenderer.SceneModel is not null )
						_wepRenderer.SceneModel.RenderingEnabled = false;
				}
				exGo.WorldScale = exSc;
			}
		}

		if ( bound )
		{
			// Exact homigrad_base parity (sh_worldmodel.lua:511, sh_holster_deploy.lua:83):
			// Fake firearms ALWAYS start on idle (deploy motion is procedural in ComputeAdditionalValues).
			// Real TPIK items (melee, grenades, tools) play deploy/draw on equip.
			if ( _usingExactReal )
			{
				if ( wid == "weapon_ducttape" )
				{
					PlayIdleExact( 0f );
				}
				else if ( def?.Category == ZWeaponCategory.Grenade && (GrenadeReady || IsCookingGrenade || GrenadePinReadyAt > 0f) )
				{
					string pbKey = GrenadeLowThrow ? "pullbacklow" : "pullbackhigh";
					bool armed = GrenadeReady || IsCookingGrenade;
					PlayWeaponAnimKeyLocal( pbKey, armed ? 0.01f : 1.5f, false, false, 0f, armed ? 0.01f : 0f );
				}
				else if ( wid == "weapon_hg_extinguisher" && (item?.ModeFlag ?? 0) != 0 && _anim.Play( "HoseEquip", 0.65f, false, false, 0.06f ) )
				{
					_lastPlayedAnimKey = "deploy";
				}
				else if ( wid is "weapon_hg_slam" or "weapon_hg_motiontracker" && _anim.Play( "tripmine_draw", 0.65f, false, false, 0.06f ) )
				{
					_lastPlayedAnimKey = "deploy";
				}
				else if ( wid == "weapon_handcuffs" && _anim.Play( "anim_draw", 0.65f, false, false, 0.06f ) )
				{
					_lastPlayedAnimKey = "deploy";
				}
				else if ( _rigExact?.AnimList is not null && _rigExact.AnimList.TryGetValue( "deploy", out var depSeq )
					&& _anim.Play( depSeq, def?.Category == ZWeaponCategory.Melee ? 0.85f : (def?.Category == ZWeaponCategory.Grenade ? 0.95f : 0.65f), false, false, 0.06f ) )
				{
					_lastPlayedAnimKey = "deploy";
				}
				else if ( _rigExact?.AnimList is not null && _rigExact.AnimList.TryGetValue( "draw", out var drSeq )
					&& _anim.Play( drSeq, def?.Category == ZWeaponCategory.Melee ? 0.85f : (def?.Category == ZWeaponCategory.Grenade ? 0.95f : 0.65f), false, false, 0.06f ) )
				{
					_lastPlayedAnimKey = "draw";
				}
				else
				{
					PlayIdleExact( 0f );
				}
			}
			else
			{
				PlayIdleExact( 0f );
			}
		}
	}

	private static void PreloadRigSounds( ZWeaponExact ex )
	{
		if ( ex is null || Application.IsDedicatedServer ) return;
		if ( ex.DeploySnd is { } ds && !string.IsNullOrEmpty( ds.Path ) ) PreloadRawSourceSound( ds.Path );
		if ( ex.HolsterSnd is { } hs && !string.IsNullOrEmpty( hs.Path ) ) PreloadRawSourceSound( hs.Path );
		if ( ex.FakeReloadSounds is { Length: > 0 } frs )
			foreach ( var s in frs ) PreloadRawSourceSound( s.Path );
		if ( ex.FakeEmptyReloadSounds is { Length: > 0 } fers )
			foreach ( var s in fers ) PreloadRawSourceSound( s.Path );
		if ( ex.ReloadSoundes is { Length: > 0 } rse )
			foreach ( var s in rse )
				if ( !string.IsNullOrEmpty( s ) && !s.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
					PreloadRawSourceSound( s );
		if ( ex.AnimsEvents is not null )
		{
			foreach ( var kv in ex.AnimsEvents )
			{
				if ( kv.Value is null ) continue;
				foreach ( var ev in kv.Value )
				{
					if ( ev.Kind != "snd" || string.IsNullOrEmpty( ev.Arg ) ) continue;
					string raw = ev.Arg;
					if ( raw.EndsWith( "shell-insert-0", StringComparison.OrdinalIgnoreCase ) )
					{
						int maxN = raw.Contains( "spas12", StringComparison.OrdinalIgnoreCase ) ? 9 : 3;
						for ( int i = 1; i <= maxN; i++ ) PreloadRawSourceSound( $"{raw}{i}.ogg" );
					}
					else if ( raw.EndsWith( "mosin_bullet_insert_", StringComparison.OrdinalIgnoreCase ) )
						for ( int i = 1; i <= 5; i++ ) PreloadRawSourceSound( $"{raw}{i}.wav" );
					else if ( raw.EndsWith( "mosin_bulletin_", StringComparison.OrdinalIgnoreCase ) )
						for ( int i = 1; i <= 4; i++ ) PreloadRawSourceSound( $"{raw}{i}.wav" );
					else if ( raw.EndsWith( "bullet_insert_0", StringComparison.OrdinalIgnoreCase ) )
						for ( int i = 1; i <= 3; i++ ) PreloadRawSourceSound( $"{raw}{i}.wav" );
					else if ( raw.EndsWith( "arrow_load_0", StringComparison.OrdinalIgnoreCase ) )
						for ( int i = 1; i <= 3; i++ ) PreloadRawSourceSound( $"{raw}{i}.wav" );
					else if ( raw.EndsWith( "arrow_fetch_0", StringComparison.OrdinalIgnoreCase ) || raw.EndsWith( "bow_pullback_0", StringComparison.OrdinalIgnoreCase ) )
						for ( int i = 1; i <= 4; i++ ) PreloadRawSourceSound( $"{raw}{i}.wav" );
					else
						PreloadRawSourceSound( raw );
				}
			}
		}
	}

	public bool PlayWeaponAnimKeyLocal( string key, float duration = 0f, bool looping = false, bool reverse = false, float blend = 0.05f, float startOffset = 0f )
	{
		if ( !string.IsNullOrEmpty( key ) && key.StartsWith( "fists_", StringComparison.OrdinalIgnoreCase ) )
		{
			_fistsAnimSeq = key;
			_fistsAnimStart = Time.Now;
			_fistsPauseUntil = 0f;
			_fistsLastEvalTime = Time.Now;
			bool isClaw = Player?.PlayerClass is ZPlayerClassId.Furry or ZPlayerClassId.HeadcrabZombie;
			float defDur = key.Equals( "fists_draw", StringComparison.OrdinalIgnoreCase )
				|| key.Equals( "fists_uppercut", StringComparison.OrdinalIgnoreCase )
				|| isClaw ? 1.0f : 0.5f;
			_fistsAnimDur = duration > 0.05f ? MathF.Max( duration, defDur * 0.75f ) : defDur;
			_swingAnim = 1f;
			return true;
		}
		if ( string.Equals( key, "cycle", StringComparison.OrdinalIgnoreCase ) )
		{
			_drawCycleStart = Time.Now;
			_drawCycleDur = duration > 0.1f ? duration : 0.5f;
		}
		if ( string.Equals( key, "attack2", StringComparison.OrdinalIgnoreCase ) && (Player?.Inventory?.ActiveWeaponId == "weapon_hg_machete") )
			_macheteShoveUntil = Time.Now + 0.5f;
		if ( _anim.Bank is null ) return false;
		_pendingMeleeHitstop = false;
		_meleeHitstopAppliedForSwing = false;
		_meleeHardHitAppliedForSwing = false;

		if ( string.Equals( key, "idle", StringComparison.OrdinalIgnoreCase ) )
			return PlayIdleExact( blend );

		// Exact sh_bullet.lua:578-580 parity: standard WorldModelFake firearms NEVER play hipfire
		// `base_fire`/`fire` sequences on shoot — doing so yanks/tilts viewmodels (e.g. v_416c) into
		// the camera and injects spurious FakeViewBobBone viewpunch on top of GetAnimShoot2 + SlideAnim.
		if ( _usingExactFake && (string.Equals( key, "fire", StringComparison.OrdinalIgnoreCase ) || string.Equals( key, "shoot", StringComparison.OrdinalIgnoreCase )) )
		{
			string wid = Player?.Inventory?.ActiveWeaponId ?? _curExact?.Id ?? "";
			if ( _rigExact?.AnimList is not null && _rigExact.AnimList.TryGetValue( key, out var explicitFireSeq ) && _anim.Play( explicitFireSeq, duration, looping, reverse, blend, startOffset ) )
			{
				_lastPlayedAnimKey = key;
				_noIdleTriggered = false;
				return true;
			}
			if ( wid is "weapon_hg_crossbow" or "weapon_hg_rebelrpg" )
			{
				if ( _anim.Play( "fire", duration, looping, reverse, blend, startOffset ) )
				{
					_lastPlayedAnimKey = "fire";
					_noIdleTriggered = false;
					return true;
				}
			}
			else if ( wid == "weapon_m249" )
			{
				if ( _anim.Play( "base_fire_3", duration, looping, reverse, blend, startOffset ) )
				{
					_lastPlayedAnimKey = "fire";
					_noIdleTriggered = false;
					return true;
				}
			}
			else if ( wid == "weapon_osipr" && (Player?.Inventory?.ActiveItem?.Clip ?? 1) <= 0 )
			{
				if ( _anim.Play( "fire_last_ironsight", duration, looping, reverse, blend, startOffset ) )
				{
					_lastPlayedAnimKey = "fire";
					_noIdleTriggered = false;
					return true;
				}
			}
			// Match sh_bullet.lua:578: reset back to idle unless NoIdleLoop
			if ( !(_rigExact?.NoIdleLoop ?? false) )
				PlayIdleExact( 0.04f );
			return false;
		}

		string curWid = _boundAnimWeaponId;
		if ( curWid == "weapon_hg_extinguisher" && string.Equals( key, "holster", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( _anim.Play( "HoseHolster", duration, looping, reverse, blend, startOffset ) )
			{
				_lastPlayedAnimKey = key;
				_noIdleTriggered = false;
				return true;
			}
		}
		if ( curWid == "weapon_hg_bow" && (string.Equals( key, "fire", StringComparison.OrdinalIgnoreCase ) || string.Equals( key, "shoot", StringComparison.OrdinalIgnoreCase )) )
		{
			bool lastArrow = (Player?.Inventory?.ActiveItem?.Clip ?? 1) <= 0;
			string bowSeq = lastArrow ? "Fire_Iron_Last" : "Fire_Iron";
			if ( _anim.Play( bowSeq, duration, looping, reverse, blend, startOffset ) || _anim.Play( "Fire_Iron", duration, looping, reverse, blend, startOffset ) )
			{
				_lastPlayedAnimKey = "fire";
				_noIdleTriggered = false;
				return true;
			}
		}
		if ( curWid is "weapon_hg_slam" or "weapon_hg_motiontracker" )
		{
			string slamSeq = key.ToLowerInvariant() switch
			{
				"deploy" or "draw" => "tripmine_draw",
				"attach" or "attack" or "use" => "throw_throw1",
				"detonate" or "attack2" => "throw_detonate",
				_ => null
			};
			if ( !string.IsNullOrEmpty( slamSeq ) && _anim.Play( slamSeq, duration, looping, reverse, blend, startOffset ) )
			{
				_lastPlayedAnimKey = key;
				_noIdleTriggered = false;
				return true;
			}
		}
		if ( curWid == "weapon_ducttape" && _anim.PauseUntil > Time.Now )
			_anim.PauseUntil = 0f;

		if ( _rigExact?.AnimList is not null && _rigExact.AnimList.TryGetValue( key, out var seqName ) )
		{
			if ( _anim.Play( seqName, duration, looping, reverse, blend, startOffset ) )
			{
				_lastPlayedAnimKey = key;
				_noIdleTriggered = false;
				return true;
			}
		}
		if ( _anim.Play( key, duration, looping, reverse, blend, startOffset ) )
		{
			_lastPlayedAnimKey = key;
			_noIdleTriggered = false;
			return true;
		}
		ZAnimBank.Sequence fallback = key switch
		{
			"fire" or "shoot" => _anim.Bank.FindFirstMatching( "fire", "base_fire", "shoot", "Fire_Iron", "Fire_Iron_Last", "anim_fire" ),
			"reload" => _anim.Bank.FindFirstMatching( "reload_tac", "reload", "base_reload" ),
			"reload_empty" => _anim.Bank.FindFirstMatching( "reload_empty", "reloadempty", "base_reloadempty", "base_reload_empty", "reload" ),
			"cycle" => _anim.Bank.FindFirstMatching( "cycle", "pump", "bolt", "fire_end" ),
			"start" => _anim.Bank.FindFirstMatching( "sgreload_start", "reload_start", "base_reload_start" ),
			"start_empty" => _anim.Bank.FindFirstMatching( "sgreload_start_empty", "reload_start_empty", "base_reload_start_empty", "sgreload_start", "reload_start" ),
			"insert" => _anim.Bank.FindFirstMatching( "sgreload_insert", "reload_insert", "base_reload_insert" ),
			"finish" => _anim.Bank.FindFirstMatching( "sgreload_finish", "reload_end", "base_reload_end" ),
			"finish_empty" => _anim.Bank.FindFirstMatching( "sgreload_finish_empty", "reload_end_empty", "sgreload_finish", "reload_end" ),
			"draw" or "deploy" => _anim.Bank.FindFirstMatching( "draw", "base_draw", "deploy", "anim_draw", "tripmine_draw", "ready" ),
			"holster" => _anim.Bank.FindFirstMatching( "HoseHolster", "holster", "base_holster" ),
			"inspect" => _anim.Bank.FindFirstMatching( "inspect", "base_inspect", "lookat" ),
			"attack" => _anim.Bank.FindFirstMatching( "stab", "stab_miss", "swing", "attack", "midslash1", "anim_fire", "throw_throw1" ),
			"attack2" => _anim.Bank.FindFirstMatching( "midslash1", "slash", "attack2", "stab", "HoseSpray", "throw_detonate" ),
			"pullbackhigh" => _anim.Bank.FindFirstMatching( "pullbackhigh", "pullback_high", "pullpin", "base_pullback", "drawbackhigh", "drawback" ),
			"pullbacklow" => _anim.Bank.FindFirstMatching( "pullbacklow", "pullback_low", "pullbackhigh", "pullback_high", "pullpin", "drawbacklow", "drawback" ),
			"throw" => _anim.Bank.FindFirstMatching( "throw", "base_throw", "throw_throw1" ),
			"lowthrow" => _anim.Bank.FindFirstMatching( "lowthrow", "lob", "roll", "throw" ),
			"heal" or "use" => _anim.Bank.FindFirstMatching( "use", "heal", "inject", "bandage", "eat", "drink" ),
			_ => null
		};
		if ( fallback is not null && _anim.Play( fallback, duration, looping, reverse, blend, startOffset ) )
		{
			_lastPlayedAnimKey = key;
			_noIdleTriggered = false;
			return true;
		}
		return false;
	}

	[Rpc.Broadcast]
	public void BroadcastWeaponAnimRpc( string key, float duration, bool looping, bool reverse, float blend )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !Networking.IsHost )
		{
			if ( string.Equals( key, "inspect", StringComparison.OrdinalIgnoreCase ) )
				_localInspectUntil = Time.Now + (duration > 0.1f ? duration : 5f);
			else if ( key is "start" or "start_empty" or "insert" or "finish" or "cycle" )
				_localShotgunReloadUntil = MathF.Max( _localShotgunReloadUntil, Time.Now + (duration > 0.05f ? duration : 0.7f) );
		}
		PlayWeaponAnimKeyLocal( key, duration, looping, reverse, blend );
	}

	private static int FindNormalizedHandBone( ZAnimBank bank, string targetName )
	{
		if ( bank.BoneByName.TryGetValue( targetName, out int idx ) )
			return idx;
		string san = ZBoneUtil.Sanitize( targetName );
		if ( !ReferenceEquals( san, targetName ) && bank.BoneByName.TryGetValue( san, out idx ) )
			return idx;
		for ( int i = 0; i < bank.Bones.Length; i++ )
		{
			if ( ZBoneUtil.NameEquals( ZValveBipedRetarget.NormalizeTpikBoneName( bank.Bones[i].Name ), targetName ) )
				return i;
		}
		return -1;
	}

	private static (Vector3 Pos, Rotation Rot)[] EvaluateBoneChainFrames( ZAnimBank bank, ZAnimBank.Sequence seq, int boneIdx )
	{
		var chain = new List<int>( 8 );
		for ( int cur = boneIdx; cur >= 0 && cur < bank.Bones.Length && chain.Count < 16; cur = bank.Bones[cur].Parent )
		{
			chain.Add( cur );
			if ( bank.Bones[cur].Parent == cur ) break;
		}
		chain.Reverse();

		var chainTracks = new ZAnimBank.Track[chain.Count];
		if ( seq.Tracks is not null )
		{
			for ( int ti = 0; ti < seq.Tracks.Length; ti++ )
			{
				var tr = seq.Tracks[ti];
				for ( int ci = 0; ci < chain.Count; ci++ )
				{
					if ( tr.BoneIdx == chain[ci] ) { chainTracks[ci] = tr; break; }
				}
			}
		}

		int fc = seq.FrameCount;
		var frames = new (Vector3 Pos, Rotation Rot)[fc];
		for ( int fi = 0; fi < fc; fi++ )
		{
			Vector3 pos = Vector3.Zero;
			Rotation rot = Rotation.Identity;
			for ( int ci = 0; ci < chain.Count; ci++ )
			{
				int bi = chain[ci];
				var tr = chainTracks[ci];
				Vector3 lp;
				Rotation lr;
				if ( tr is not null && tr.Pos is { Length: > 0 } && tr.Rot is { Length: > 0 } )
				{
					int idx = tr.IsConst ? 0 : Math.Min( fi, tr.Pos.Length - 1 );
					lp = tr.Pos[idx];
					lr = tr.Rot[idx];
				}
				else
				{
					lp = bank.Bones[bi].BindPos;
					lr = bank.Bones[bi].BindRot;
				}
				pos += rot * lp;
				rot = (rot * lr).Normal;
			}
			frames[fi] = (pos, rot);
		}
		return frames;
	}

	private static float ComputeHandMotionSpan( (Vector3 Pos, Rotation Rot)[] frames )
	{
		if ( frames is null || frames.Length < 2 ) return 0f;
		var p0 = frames[0].Pos;
		float maxD = 0f;
		for ( int i = 1; i < frames.Length; i++ )
		{
			float d = (frames[i].Pos - p0).Length;
			if ( d > maxD ) maxD = d;
		}
		return maxD;
	}

	private static bool TryGetCalibratedMeleeApex( string bankKey, string seqName, out float apex )
	{
		apex = 0f;
		if ( string.IsNullOrEmpty( bankKey ) || string.IsNullOrEmpty( seqName ) ) return false;
		// Live-mesh camera-space verified strike-contact apexes (ModelRenderer.Bounds.Center vs scene.Camera; #536):
		// Fast 30fps NMRIH swings cross the entire 16:9 viewport in ~1 frame, so sub-frame calibration keeps the
		// axe head, hammer head, bat barrel, machete blade, sledge, crowbar & leadpipe visibly planted on the wall
		// (NEVER cocked off right/top edge AND NEVER already plunged below the bottom edge).
		if ( seqName.Equals( "Attack_Quick", StringComparison.OrdinalIgnoreCase )
			|| seqName.Equals( "Attack_Quick_1_flashlight", StringComparison.OrdinalIgnoreCase )
			|| seqName.Equals( "Attack_Quick_flashlight", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( bankKey.Contains( "v_me_bat_metal", StringComparison.OrdinalIgnoreCase ) ) { apex = 0.254f; return true; }
			if ( bankKey.Contains( "v_me_hatchet", StringComparison.OrdinalIgnoreCase ) ) { apex = 0.255f; return true; }
			if ( bankKey.Contains( "v_me_machete", StringComparison.OrdinalIgnoreCase ) ) { apex = 0.252f; return true; }
			if ( bankKey.Contains( "v_me_sledge", StringComparison.OrdinalIgnoreCase ) ) { apex = 0.246f; return true; }
			if ( bankKey.Contains( "v_me_fubar", StringComparison.OrdinalIgnoreCase ) ) { apex = 0.302f; return true; }
			if ( bankKey.Contains( "v_me_pipe_lead", StringComparison.OrdinalIgnoreCase ) ) { apex = 0.291f; return true; }
			if ( bankKey.Contains( "v_tool_extinguisher", StringComparison.OrdinalIgnoreCase ) ) { apex = 0.262f; return true; }
		}
		if ( bankKey.Contains( "c_knife_t", StringComparison.OrdinalIgnoreCase )
			&& seqName.Equals( "stab_miss", StringComparison.OrdinalIgnoreCase ) )
		{
			apex = 0.302f;
			return true;
		}
		return false;
	}

	private static float GetMeleeContactApexCycle( ZAnimBank bank, ZAnimBank.Sequence seq, ZWeaponExact rigExact, ZWeaponExact curExact )
	{
		if ( bank is null || seq is null || seq.FrameCount <= 1 || bank.Bones is null || bank.Bones.Length == 0 )
			return 0.255f;
		string wid = curExact?.Id ?? rigExact?.Id ?? "";
		string cacheKey = $"{wid}|{bank.Key}|{seq.Name}";
		if ( MeleeContactApexCache.TryGetValue( cacheKey, out float cached ) )
			return cached;

		if ( TryGetCalibratedMeleeApex( bank.Key, seq.Name, out float calibrated ) )
		{
			MeleeContactApexCache[cacheKey] = calibrated;
			return calibrated;
		}

		int rhIdx = FindNormalizedHandBone( bank, "ValveBiped.Bip01_R_Hand" );
		int lhIdx = FindNormalizedHandBone( bank, "ValveBiped.Bip01_L_Hand" );
		int bb = curExact?.BaseBone ?? rigExact?.BaseBone ?? -1;
		bool useBaseBone = bb >= 0 && bb < bank.Bones.Length;
		int trackIdx = useBaseBone ? bb : (rhIdx >= 0 ? rhIdx : lhIdx);
		if ( trackIdx < 0 )
		{
			MeleeContactApexCache[cacheKey] = 0.255f;
			return 0.255f;
		}

		var frames = EvaluateBoneChainFrames( bank, seq, trackIdx );
		float span = ComputeHandMotionSpan( frames );
		if ( span < 2.0f && rhIdx >= 0 && trackIdx != rhIdx )
		{
			frames = EvaluateBoneChainFrames( bank, seq, rhIdx );
			span = ComputeHandMotionSpan( frames );
			useBaseBone = false;
		}
		bool isShove = seq.Name is not null && seq.Name.Contains( "shove", StringComparison.OrdinalIgnoreCase );
		if ( lhIdx >= 0 && (isShove || span < 4.5f) )
		{
			var lFrames = EvaluateBoneChainFrames( bank, seq, lhIdx );
			float lSpan = ComputeHandMotionSpan( lFrames );
			if ( (isShove && lSpan > span) || (span < 4.5f && lSpan > span * 1.5f) )
			{
				frames = lFrames;
				useBaseBone = false;
			}
		}

		// 8x sub-frame sampling in ACTUAL 1P camera space (HoldPos + HoldAng + WeaponPos bias) matching ZAnimPlayer Lerp/Slerp (#534/#536)
		var holdPos = rigExact?.HoldPos ?? Vector3.Zero;
		var holdRot = (rigExact?.HoldAng ?? Angles.Zero).ToRotation();
		var wepOff = useBaseBone ? ((curExact?.WeaponPos ?? rigExact?.WeaponPos ?? Vector3.Zero) * 0.35f) : Vector3.Zero;
		bool hasWepOff = wepOff.LengthSquared > 0.001f;
		int fc = seq.FrameCount;
		const int Sub = 8;
		int total = (fc - 1) * Sub + 1;
		var camPts = new Vector3[total];
		for ( int si = 0; si < total; si++ )
		{
			int f0 = Math.Min( fc - 1, si / Sub );
			int f1 = Math.Min( fc - 1, f0 + 1 );
			float frac = (si - f0 * Sub) / (float)Sub;
			var lp = Vector3.Lerp( frames[f0].Pos, frames[f1].Pos, frac );
			if ( hasWepOff )
			{
				var lr = Rotation.Slerp( frames[f0].Rot, frames[f1].Rot, frac );
				lp += lr * wepOff;
			}
			camPts[si] = holdPos + holdRot * lp;
		}

		float invDenom = 1f / (total - 1);
		var p0 = camPts[0];
		const float TanH = 1.0f;          // 90 deg horizontal FOV
		const float TanV = 9.0f / 16.0f;  // 16:9 vertical half-tan

		float bestScore = float.NegativeInfinity;
		float bestCyc = 0.255f;
		for ( int pass = 0; pass < 2; pass++ )
		{
			float minCamX = pass == 0 ? 8.0f : 2.0f;
			for ( int si = 0; si < total; si++ )
			{
				float cyc = si * invDenom;
				if ( cyc < 0.04f || cyc > 0.46f ) continue;
				var cp = camPts[si];
				if ( (cp - p0).Length < 1.0f ) continue;
				if ( cp.x < minCamX ) continue;

				var prev = camPts[Math.Max( 0, si - Sub )];
				float dx = cp.x - prev.x;
				float spd = (cp - prev).Length;
				// Reject early windup frames retreating backward toward camera
				if ( dx < -1.0f && cyc < 0.22f ) continue;

				float sx = (-cp.y / cp.x) / TanH;
				float sy = (cp.z / cp.x) / TanV;
				float outX = MathF.Max( 0f, MathF.Abs( sx ) - 0.45f );
				float outYBot = MathF.Max( 0f, -0.42f - sy );
				float outYTop = MathF.Max( 0f, sy - 0.25f );
				float dropZ = MathF.Max( 0f, -5.0f - cp.z );

				// Peak visible wall-strike contact (camUp ~ -2..-5, NEVER dropped to bottom edge)
				float score = cp.x * 0.90f
					- 9.0f * MathF.Abs( sx )
					- 26.0f * outX
					- 45.0f * outYBot
					- 35.0f * outYTop
					- 3.5f * dropZ
					- 6.0f * MathF.Abs( sy + 0.22f )
					+ 0.35f * MathF.Min( spd, 15.0f )
					- 14.0f * cyc;
				if ( score > bestScore )
				{
					bestScore = score;
					bestCyc = cyc;
				}
			}
			if ( bestScore > float.NegativeInfinity ) break;
		}

		MeleeContactApexCache[cacheKey] = bestCyc;
		return bestCyc;
	}

	private void TryConsumePendingMeleeHitstop( ZPlayer ply )
	{
		if ( !_pendingMeleeHitstop ) return;
		if ( _anim.Current is null || _anim.IsFinished || _lastPlayedAnimKey is not ("attack" or "attack2") )
		{
			_pendingMeleeHitstop = false;
			return;
		}
		float predictedCycle = (!_anim.Looping && !_anim.Reverse && Time.Now >= _anim.PauseUntil)
			? (1f - Math.Clamp( (_anim.EndTime - Time.Now) / MathF.Max( _anim.Duration, 0.001f ), 0f, 1f ))
			: _anim.Cycle;
		if ( MathF.Max( _anim.Cycle, predictedCycle ) >= _pendingMeleeHitstopCycle )
		{
			_anim.SetCycle( _pendingMeleeHitstopCycle );
			TriggerMeleeContactHitstop( ply, _pendingMeleeHitstopDur, _pendingMeleeHitstopHard );
		}
	}

	private void TriggerMeleeContactHitstop( ZPlayer ply, float pauseSec, bool hardStop )
	{
		_pendingMeleeHitstop = false;
		_meleeHitstopAppliedForSwing = true;
		if ( hardStop ) _meleeHardHitAppliedForSwing = true;

		// Exact weapon_melee.lua:1201-1244:
		// - hardStop (walls/doors/props/blocks/parries/nails/AnimAlwaysBack): DEAD STOP pauseSec on strike spot -> heavy two-stage pullback (0.20x for 0.20s -> 0.80x to Cycle=0)
		// - soft flesh cleave: DEAD STOP pauseSec in flesh -> weighted 0.67x forward cleave to Cycle=1
		if ( hardStop )
			_anim.StopAndReverseAfterPause( pauseSec, 0.20f, 0.20f, 0.80f );
		else
			_anim.StopAndSlowForwardAfterPause( pauseSec, 0.67f );

		// Subtle forward bite & weight press INTO the strike spot (ZERO backward yank during freeze; #522/#529)
		float biteMul = hardStop ? 1.10f : 0.85f;
		float sideSign = string.Equals( _lastPlayedAnimKey, "attack2", StringComparison.OrdinalIgnoreCase ) ? -1f : 1f;
		_meleeImpactPos = new Vector3( 0.85f * biteMul, sideSign * 0.20f * biteMul, -0.25f * biteMul );
		_meleeImpactAng = new Angles( 1.8f * biteMul, sideSign * 0.9f * biteMul, sideSign * 2.0f * biteMul );
		if ( ply.IsValid() && ply.Retarget.IsValid() )
			ply.Retarget.TriggerAttackHitstop( pauseSec );
	}

	[Rpc.Broadcast]
	private void BroadcastMeleeHitstopRpc( bool bounceBack, float pauseSec )
	{
		if ( Application.IsDedicatedServer ) return;
		float p = Math.Clamp( pauseSec, 0.05f, 0.24f );
		if ( _anim.Current is not null && _anim.Bank is not null )
		{
			if ( _lastPlayedAnimKey is not ("attack" or "attack2") )
			{
				// Firearm buttstock bash (Combat.cs) plays over idle; keep crisp 3P hitstop without freezing idle
				if ( Player is { IsValid: true } bp && bp.Retarget.IsValid() && bp.Inventory?.ActiveDef?.Category != ZWeaponCategory.Melee )
					bp.Retarget.TriggerAttackHitstop( p );
				return;
			}
			// Exact weapon_melee.lua:1201: allow a hard wall/world stop to override an earlier soft flesh cleave in the same swing
			if ( _meleeHardHitAppliedForSwing || (!bounceBack && _meleeHitstopAppliedForSwing) )
				return;

			float apex = GetMeleeContactApexCycle( _anim.Bank, _anim.Current, _rigExact, _curExact );
			if ( _anim.Cycle <= MathF.Min( apex + 0.16f, 0.65f ) )
			{
				// Always arm via _pendingMeleeHitstop so OnUpdate snaps Cycle, _meleeImpactPos, _exchangeGo, AND TPIK hands atomically on the exact same rendered frame (#534)
				float targetCycle = _anim.Cycle < apex - 0.005f ? apex : MathF.Max( _anim.Cycle, apex );
				_pendingMeleeHitstopCycle = _pendingMeleeHitstop ? MathF.Min( _pendingMeleeHitstopCycle, targetCycle ) : targetCycle;
				_pendingMeleeHitstopDur = _pendingMeleeHitstop ? MathF.Max( _pendingMeleeHitstopDur, p ) : p;
				_pendingMeleeHitstopHard = _pendingMeleeHitstop ? (_pendingMeleeHitstopHard || bounceBack) : bounceBack;
				_pendingMeleeHitstop = true;
			}
		}
		else if ( FistsRaised )
		{
			float fp = Math.Clamp( pauseSec, 0.05f, 0.18f );
			_fistsPauseUntil = MathF.Max( _fistsPauseUntil, Time.Now + fp );
			_fistsLastEvalTime = Time.Now;
			bool upper = string.Equals( _fistsAnimSeq, "fists_uppercut", StringComparison.OrdinalIgnoreCase );
			bool left = string.Equals( _fistsAnimSeq, "fists_left", StringComparison.OrdinalIgnoreCase );
			float s = upper ? 1.25f : 1.0f;
			float lr = left ? -1f : 1f;
			_fistsImpactPos = new Vector3( 0.90f * s, lr * 0.25f * s, upper ? 0.5f : -0.2f );
			_fistsImpactAng = new Angles( upper ? -2.2f : 1.8f, lr * 1.4f * s, lr * 2.4f * s );
			if ( Player is { IsValid: true } ply && ply.Retarget.IsValid() )
				ply.Retarget.TriggerAttackHitstop( fp );
		}
		else if ( Player is { IsValid: true } fallbackPly && fallbackPly.Retarget.IsValid() )
		{
			fallbackPly.Retarget.TriggerAttackHitstop( p );
		}
	}

	private void ResetReloadTrackers()
	{
		_firedReloadSounds.Clear();
		_firedReloadEvents.Clear();
		_pendingBoneRestores.Clear();
		_magDroppedThisReload = false;
		// Clear transient reload bone hides so cancelling or switching mid-reload never leaves magazines hidden
		_anim.ClearBoneOverrides();
		ReapplyStaticBoneHides();
	}

	private void ApplyAnimEventAction( ZPlayer ply, ZWeaponDef def, ZWeaponExact rig, ZReloadEventSpec ev )
	{
		if ( ev.Kind == "snd" && !string.IsNullOrEmpty( ev.Arg ) )
		{
			string sp = CompleteAnimEventSoundPath( ev.Arg );
			PlayRawSourceSound( sp, ply.GetEyeTransform().Position, 0.55f, Game.Random.Float( 0.96f, 1.04f ) );
		}
		else if ( ev.Kind == "bone" && !string.IsNullOrEmpty( ev.Arg ) )
		{
			string targetBone = RemapSubstitutedBone( ev.Arg );
			if ( ev.DelaySec > 0.001f )
			{
				float baseRel = rig?.ReloadTime > 0.1f ? rig.ReloadTime : 2f;
				float stamMul = Math.Clamp( ReloadDuration / baseRel, 0.4f, 2.2f );
				_pendingBoneRestores.Add( (Time.Now + ev.DelaySec * stamMul, targetBone, !ev.Flag) );
			}
			else
			{
				_anim.SetBoneHidden( targetBone, !ev.Flag );
			}
		}
		else if ( ev.Kind == "mag" && !_magDroppedThisReload )
		{
			_magDroppedThisReload = true;
			SpawnDroppedMag( ply, rig, ev );
		}
		else if ( ev.Kind == "shell" && def is not null )
		{
			EjectShellFromWeapon( ply, def, ply.GetEyeTransform().Right );
		}
		else if ( ev.Kind == "bodygroup" && _wepRenderer.IsValid() && !_isSubstitutedModel )
		{
			if ( int.TryParse( ev.Arg, out int bgIdx ) )
				_wepRenderer.SetBodyGroup( bgIdx, (int)MathF.Round( ev.Val ) );
			else if ( !string.IsNullOrEmpty( ev.Arg ) )
				_wepRenderer.SetBodyGroup( ev.Arg, (int)MathF.Round( ev.Val ) );
		}
		else if ( ev.Kind == "skin" && _wepRenderer.IsValid() && _wepRenderer.Model is not null )
		{
			int sk = (int)MathF.Round( ev.Val );
			string grp = sk >= 0 && sk < _wepRenderer.Model.MaterialGroupCount
				? _wepRenderer.Model.GetMaterialGroupName( sk )
				: sk.ToString();
			_wepRenderer.MaterialGroup = !string.IsNullOrEmpty( grp ) ? grp : sk.ToString();
		}
	}

	/// <summary>Runs on both host (audio) and clients (mag bone hiding + dropped mag) using exact part = Clamp(1.15 - (time2 - now)/dur, 0, 1.15).</summary>
	private void TickReloadTimeline( ZPlayer ply, ZWeaponDef def, ZWeaponItem item )
	{
		// Process any scheduled delayed PullLHTowards bone restores
		if ( _pendingBoneRestores.Count > 0 )
		{
			for ( int i = _pendingBoneRestores.Count - 1; i >= 0; i-- )
			{
				if ( Time.Now >= _pendingBoneRestores[i].At )
				{
					_anim.SetBoneHidden( _pendingBoneRestores[i].Bone, _pendingBoneRestores[i].Hidden );
					_pendingBoneRestores.RemoveAt( i );
				}
			}
		}

		if ( !IsReloading )
		{
			if ( _wasReloadingLocal )
			{
				_wasReloadingLocal = false;
				// Exact #183 fix: if reload completed normally (not cancelled), flush late unfired sound keyframes (t <= 1.05f, e.g. boltrelease)
				if ( !Application.IsDedicatedServer && def is not null && !def.ShellReload && _rigExact is not null
					&& GetReloadRemaining() <= 0.15f )
				{
					if ( _usingExactFake )
					{
						var snds = ReloadWasEmpty && _rigExact.FakeEmptyReloadSounds is { Length: > 0 }
							? _rigExact.FakeEmptyReloadSounds
							: _rigExact.FakeReloadSounds;
						if ( snds is not null )
						{
							for ( int i = 0; i < snds.Length; i++ )
							{
								if ( _firedReloadSounds.Contains( i ) ) continue;
								if ( snds[i].Time <= 1.05f && !string.IsNullOrEmpty( snds[i].Path ) )
								{
									_firedReloadSounds.Add( i );
									PlayRawSourceSound( snds[i].Path, ply.GetEyeTransform().Position, 0.55f, Game.Random.Float( 0.98f, 1.02f ) );
								}
							}
						}
					}
					else if ( _rigExact.ReloadSoundes is { Length: > 0 } legFlush )
					{
						int lastIdx = legFlush.Length - 1;
						if ( !_firedReloadSounds.Contains( lastIdx ) && !string.IsNullOrEmpty( legFlush[lastIdx] )
							&& !legFlush[lastIdx].Equals( "none", StringComparison.OrdinalIgnoreCase ) )
						{
							_firedReloadSounds.Add( lastIdx );
							PlayRawSourceSound( legFlush[lastIdx], ply.GetEyeTransform().Position, 0.55f, Game.Random.Float( 0.98f, 1.02f ) );
						}
					}
				}
				ResetReloadTrackers();
				if ( _anim.Bank is not null && !def.ShellReload )
					PlayIdleExact( 0.08f );
			}
			return;
		}
		if ( !_wasReloadingLocal )
		{
			_wasReloadingLocal = true;
			_localReloadStartTime = Time.Now;
			ResetReloadTrackers();
		}

		var rig = _rigExact;
		if ( rig is null || def is null || def.ShellReload ) return;
		float dur = MathF.Max( ReloadDuration, 0.1f );
		float rem = GetReloadRemaining();
		float part = Math.Clamp( 1.15f - (rem - 0.05f) / dur, 0f, 1.15f );

		if ( _usingExactFake )
		{
			// Sound keyframes (all clients, never host-only since PlayRawSourceSound is local!)
			if ( !Application.IsDedicatedServer )
			{
				var snds = ReloadWasEmpty && rig.FakeEmptyReloadSounds is { Length: > 0 }
					? rig.FakeEmptyReloadSounds
					: rig.FakeReloadSounds;
				if ( snds is not null )
				{
					for ( int i = 0; i < snds.Length; i++ )
					{
						if ( _firedReloadSounds.Contains( i ) ) continue;
						if ( part >= snds[i].Time )
						{
							_firedReloadSounds.Add( i );
							if ( !string.IsNullOrEmpty( snds[i].Path ) )
								PlayRawSourceSound( snds[i].Path, ply.GetEyeTransform().Position, 0.55f, Game.Random.Float( 0.98f, 1.02f ) );
						}
					}
				}
			}

			// Event keyframes (shared: hide/show mag bones, spawn dropped mag, shell/bodygroup/skin)
			if ( !Application.IsDedicatedServer && rig.FakeReloadEvents is { Length: > 0 } evs )
			{
				for ( int i = 0; i < evs.Length; i++ )
				{
					if ( _firedReloadEvents.Contains( i ) ) continue;
					var ev = evs[i];
					if ( ev.EmptyOnly && !ReloadWasEmpty ) { _firedReloadEvents.Add( i ); continue; }
					if ( ev.TacticalOnly && ReloadWasEmpty ) { _firedReloadEvents.Add( i ); continue; }
					if ( part >= MathF.Max( ev.Time, 0.15f ) )
					{
						_firedReloadEvents.Add( i );
						ApplyAnimEventAction( ply, def, rig, ev );
					}
				}
			}
		}
		else if ( !Application.IsDedicatedServer && rig.ReloadSoundes is { Length: > 0 } legSnds )
		{
			// Exact 1-based GLua ReloadSoundes indexing
			int idx = (int)MathF.Floor( part * legSnds.Length ) - 1;
			if ( idx >= 0 && idx < legSnds.Length && !_firedReloadSounds.Contains( idx ) )
			{
				_firedReloadSounds.Add( idx );
				string sp = legSnds[idx];
				if ( !string.IsNullOrEmpty( sp ) && !sp.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
					PlayRawSourceSound( sp, ply.GetEyeTransform().Position, 0.55f, Game.Random.Float( 0.98f, 1.02f ) );
			}
		}
	}

	private static string CompleteAnimEventSoundPath( string raw )
	{
		if ( string.IsNullOrEmpty( raw ) ) return raw;
		if ( raw.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase )
			|| raw.EndsWith( ".ogg", StringComparison.OrdinalIgnoreCase )
			|| raw.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase )
			|| raw.EndsWith( ".vsnd", StringComparison.OrdinalIgnoreCase ) )
			return raw;
		if ( raw.EndsWith( "shell-insert-0", StringComparison.OrdinalIgnoreCase ) )
		{
			int maxN = raw.Contains( "spas12", StringComparison.OrdinalIgnoreCase ) ? 9 : 3;
			return $"{raw}{Game.Random.Int( 1, maxN )}.ogg";
		}
		if ( raw.EndsWith( "mosin_bullet_insert_", StringComparison.OrdinalIgnoreCase ) )
			return $"{raw}{Game.Random.Int( 1, 5 )}.wav";
		if ( raw.EndsWith( "mosin_bulletin_", StringComparison.OrdinalIgnoreCase ) )
			return $"{raw}{Game.Random.Int( 1, 4 )}.wav";
		if ( raw.EndsWith( "bullet_insert_0", StringComparison.OrdinalIgnoreCase ) )
			return $"{raw}{Game.Random.Int( 1, 3 )}.wav";
		if ( raw.EndsWith( "arrow_load_0", StringComparison.OrdinalIgnoreCase ) )
			return $"{raw}{Game.Random.Int( 1, 3 )}.wav";
		if ( raw.EndsWith( "arrow_fetch_0", StringComparison.OrdinalIgnoreCase ) )
			return $"{raw}{Game.Random.Int( 1, 4 )}.wav";
		if ( raw.EndsWith( "bow_pullback_0", StringComparison.OrdinalIgnoreCase ) )
			return $"{raw}{Game.Random.Int( 1, 4 )}.wav";
		return raw;
	}

	private void TickAnimEvents( ZPlayer ply, ZWeaponDef def, ZWeaponExact rig )
	{
		if ( Application.IsDedicatedServer || rig?.AnimsEvents is null || _anim.Current is null ) return;
		string seqName = _anim.CurrentName;
		if ( seqName != _lastAnimEventSeq || MathF.Abs( _anim.EndTime - _lastAnimEventEndTime ) > 0.005f )
		{
			_firedAnimEvents.Clear();
			_lastAnimEventSeq = seqName;
			_lastAnimEventEndTime = _anim.EndTime;
		}
		ZReloadEventSpec[] evs = null;
		if ( !string.IsNullOrEmpty( seqName ) )
		{
			if ( !rig.AnimsEvents.TryGetValue( seqName, out evs ) )
			{
				foreach ( var kv in rig.AnimsEvents )
					if ( kv.Key.Equals( seqName, StringComparison.OrdinalIgnoreCase ) ) { evs = kv.Value; break; }
			}
		}
		if ( evs is null && !string.IsNullOrEmpty( _lastPlayedAnimKey ) )
		{
			if ( !rig.AnimsEvents.TryGetValue( _lastPlayedAnimKey, out evs ) )
			{
				foreach ( var kv in rig.AnimsEvents )
					if ( kv.Key.Equals( _lastPlayedAnimKey, StringComparison.OrdinalIgnoreCase ) ) { evs = kv.Value; break; }
			}
		}
		if ( evs is null || evs.Length == 0 ) return;

		float cyc = _anim.Cycle;
		for ( int i = 0; i < evs.Length; i++ )
		{
			if ( _firedAnimEvents.Contains( i ) ) continue;
			var ev = evs[i];
			if ( ev.EmptyOnly && !ReloadWasEmpty ) { _firedAnimEvents.Add( i ); continue; }
			if ( ev.TacticalOnly && ReloadWasEmpty ) { _firedAnimEvents.Add( i ); continue; }
			if ( cyc >= MathF.Max( ev.Time, 0f ) )
			{
				_firedAnimEvents.Add( i );
				ApplyAnimEventAction( ply, def, rig, ev );
			}
		}
	}

	private void ApplyGrenadeBoneVisibility( string weaponId )
	{
		// Exact ItemsBones per grenade weapon (weapon_hg_*_tpik.lua)
		switch ( weaponId )
		{
			case "weapon_hg_f1_tpik":
			case "weapon_hg_flashbang_tpik":
				_anim.SetBoneHidden( "58", !GrenadeShowBody );
				_anim.SetBoneHidden( "57", !GrenadeShowSpoon );
				_anim.SetBoneHidden( "59", !GrenadeShowPin );
				_anim.SetBoneHidden( "60", !GrenadeShowPin );
				_anim.SetBoneHidden( "61", !GrenadeShowPin );
				break;
			case "weapon_hg_rgd_tpik":
			case "weapon_hg_type59_tpik":
				_anim.SetBoneHidden( "53", !GrenadeShowBody );
				_anim.SetBoneHidden( "52", !GrenadeShowSpoon );
				_anim.SetBoneHidden( "54", !GrenadeShowPin );
				_anim.SetBoneHidden( "55", !GrenadeShowPin );
				_anim.SetBoneHidden( "56", !GrenadeShowPin );
				break;
			case "weapon_hg_hl2nade_tpik":
				_anim.SetBoneHidden( "39", !GrenadeShowBody );
				_anim.SetBoneHidden( "40", !GrenadeShowPin );
				_anim.SetBoneHidden( "41", !GrenadeShowPin );
				break;
			case "weapon_hg_molotov_tpik":
				// Note: Lua Spoon={0} is the root skeleton bone; never scale bone 0 to 0 or arms vanish.
				// Bones 58..61 are Zippo/Zippo_TOP/Zippo_SNAP/Fire_Lighter (children of 57=Weapon); 62..71 are Liq_base..Spoon.
				_anim.SetBoneHidden( "57", !GrenadeShowBody );
				for ( int b = 62; b <= 71; b++ )
					_anim.SetBoneHidden( b.ToString(), !GrenadeShowBody );
				_anim.SetBoneHidden( "58", !GrenadeShowPin );
				_anim.SetBoneHidden( "59", !GrenadeShowPin );
				_anim.SetBoneHidden( "60", !GrenadeShowPin );
				_anim.SetBoneHidden( "61", !GrenadeShowPin );
				break;
			case "weapon_hg_pipebomb_tpik":
			case "weapon_hg_smokenade_tpik":
				// Hide ONLY bottle/liquid/rag/spoon children (62..71) — never bone 57 ("Weapon"), which would cascade-hide Zippo 58..61!
				// When _exchangeMr.Model is loaded, _wepRenderer is cleanly disabled in EvaluateWeaponAnim (zero DBL_MESH!).
				for ( int b = 62; b <= 71; b++ )
					_anim.SetBoneHidden( b.ToString(), true );
				_anim.SetBoneHidden( "58", !GrenadeShowPin );
				_anim.SetBoneHidden( "59", !GrenadeShowPin );
				_anim.SetBoneHidden( "60", !GrenadeShowPin );
				_anim.SetBoneHidden( "61", !GrenadeShowPin );
				break;
			case "weapon_hg_bugbait":
			case "weapon_hg_snowball":
				break;
			default:
				// weapon_hg_grenade_tpik (M67)
				_anim.SetBoneHidden( "57", !GrenadeShowBody );
				_anim.SetBoneHidden( "58", !GrenadeShowSpoon );
				_anim.SetBoneHidden( "59", !GrenadeShowPin );
				_anim.SetBoneHidden( "60", !GrenadeShowPin );
				_anim.SetBoneHidden( "61", !GrenadeShowPin );
				break;
		}
	}

	public static void PreloadRawSourceSound( string rawPath )
	{
		if ( string.IsNullOrEmpty( rawPath ) || Application.IsDedicatedServer ) return;
		string clean = rawPath.Replace( '\\', '/' ).TrimStart( '/', ')', '^', '*', '#', '@', '<', '>', '!' );
		string res = clean.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) ? clean : $"mount://gmod/sound/{clean}.vsnd";
		ZGModContent.PreloadSound( res );
		if ( clean.StartsWith( "zcitysnd/sound/", StringComparison.OrdinalIgnoreCase ) )
			ZGModContent.PreloadSound( $"mount://gmod/sound/{clean["zcitysnd/sound/".Length..]}.vsnd" );
	}

	public static void PlayRawSourceSound( string rawPath, Vector3 pos, float volume = 0.6f, float pitch = 1f )
	{
		if ( string.IsNullOrEmpty( rawPath ) ) return;
		string clean = rawPath.Replace( '\\', '/' ).TrimStart( '/', ')', '^', '*', '#', '@', '<', '>', '!' );
		bool looksLikeSoundScript = !clean.Contains( '/' )
			&& !clean.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase )
			&& !clean.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase )
			&& !clean.EndsWith( ".ogg", StringComparison.OrdinalIgnoreCase )
			&& !clean.EndsWith( ".vsnd", StringComparison.OrdinalIgnoreCase );
		if ( looksLikeSoundScript && ZGModContent.TryPlaySoundScript( rawPath, pos, volume, pitch ) )
			return;
		string res = clean.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) ? clean : $"mount://gmod/sound/{clean}.vsnd";
		if ( ZGModContent.TryPlayMountedSound( res, pos, volume, pitch ) ) return;
		if ( clean.StartsWith( "zcitysnd/sound/", StringComparison.OrdinalIgnoreCase )
			&& ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{clean["zcitysnd/sound/".Length..]}.vsnd", pos, volume, pitch ) )
			return;
		if ( !looksLikeSoundScript )
			ZGModContent.TryPlaySoundScript( rawPath, pos, volume, pitch );
	}

	private static void ApplyProxyMagBoneMask( SkinnedModelRenderer smr, string[] keepBoneKeys )
	{
		if ( !smr.IsValid() || smr.Model is null || smr.SceneModel is null || keepBoneKeys is null || keepBoneKeys.Length == 0 ) return;
		var keepIdx = new HashSet<int>();
		var keepNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var k in keepBoneKeys )
		{
			if ( int.TryParse( k, out int bi ) ) keepIdx.Add( bi );
			else if ( !string.IsNullOrEmpty( k ) )
			{
				keepNames.Add( k );
				keepNames.Add( ZBoneUtil.Sanitize( k ) );
			}
		}
		var allBones = smr.Model.Bones.AllBones;
		var rootTx = smr.WorldTransform;
		for ( int i = 0; i < allBones.Count; i++ )
		{
			string bName = allBones[i].Name;
			if ( !keepIdx.Contains( i ) && !keepNames.Contains( bName ) && !keepNames.Contains( ZBoneUtil.Sanitize( bName ) ) )
				smr.SceneModel.SetBoneOverride( i, new Transform( rootTx.Position, rootTx.Rotation, 0.0001f ) );
		}
	}

	private static string[] GetProxyMagKeepBoneKeys( string weaponId, string magModel, string[] specKeep )
	{
		if ( specKeep is { Length: > 0 } ) return specKeep;
		string ml = (magModel ?? "").ToLowerInvariant();
		if ( weaponId is "weapon_ac556" or "weapon_mini14" || ml.Contains( "c_ur_mini14" ) ) return [ "49" ];
		if ( weaponId is "weapon_ar15" or "weapon_ar_pistol" or "weapon_colt9mm" or "weapon_m16a2" || ml.Contains( "c_ud_m16" ) ) return [ "52", "55" ];
		if ( weaponId == "weapon_p90" || ml.Contains( "c_mwr_p90" ) ) return [ "14", "15" ];
		if ( weaponId == "weapon_p22" || ml.Contains( "c_p22" ) ) return [ "92" ];
		if ( weaponId is "weapon_m1911" or "weapon_m45" || ml.Contains( "c_ur_m1911" ) ) return [ "54", "55" ];
		return null;
	}

	private void SpawnDroppedMag( ZPlayer ply, ZWeaponExact rig, ZReloadEventSpec ev )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || string.IsNullOrEmpty( rig.MagModel ) ) return;
		string res = ZGModContent.ResolvePath( "mount://gmod/" + rig.MagModel + ".vmdl" );
		if ( string.IsNullOrEmpty( res ) ) return;

		string wid = rig.Id ?? "";
		bool dontChangePhys = ev.DontChangePhys || wid is "weapon_ac556" or "weapon_ak200" or "weapon_ak203" or "weapon_ak74" or "weapon_ak74u"
			or "weapon_ar15" or "weapon_ar_pistol" or "weapon_colt9mm" or "weapon_hk416" or "weapon_m16a2"
			or "weapon_mini14" or "weapon_mp5" or "weapon_m1911" or "weapon_m45" or "weapon_tokarev";
		string[] proxyKeep = GetProxyMagKeepBoneKeys( wid, rig.MagModel, ev.ProxyKeepBones );
		string magBgs = _isSubstitutedModel
			? null
			: (!string.IsNullOrEmpty( ev.MagBodyGroups )
				? ev.MagBodyGroups
				: (wid is "weapon_svd" or "weapon_sr25" or "weapon_toz106"
					? "111111"
					: (wid is "weapon_ar15" or "weapon_ar_pistol" or "weapon_colt9mm" ? rig.FakeBodyGroups : null)));
		var extraForce = ev.Vec;

		var eye = ply.GetEyeTransform();
		Vector3 spawnPos = _wepModelGo.IsValid() ? _wepModelGo.WorldPosition : eye.Position;
		Rotation spawnRot = _wepModelGo.IsValid() ? _wepModelGo.WorldRotation : eye.Rotation;
		// Exact cl_shells.lua:144-212: default lmagang is Angles.Zero (not 5° yaw!), and visual mesh sits on child when !dontChangePhys
		var lpos = rig.LMagPos != Vector3.Zero ? rig.LMagPos : new Vector3( -5f, 0f, 0f );
		var lang = rig.LMagAng;
		string bone = RemapSubstitutedBone( !string.IsNullOrEmpty( rig.FakeMagDropBone ) ? rig.FakeMagDropBone : "Magazine" );
		if ( _anim.TryGetBoneWorld( bone, out var btx ) || _anim.TryGetBoneWorld( "Magazine", out btx ) || _anim.TryGetBoneWorld( "ValveBiped.Bip01_L_Hand", out btx ) )
		{
			var lpos2 = rig.LMagPos2 != Vector3.Zero ? rig.LMagPos2 : new Vector3( 0f, 5f, 0f );
			var lang2 = rig.LMagAng2;
			var ltx = btx.WithScale( 1f ).ToWorld( new Transform( lpos2, lang2.ToRotation() ) );
			var rot = ltx.Rotation * Rotation.FromAxis( Vector3.Up, -90f );
			if ( dontChangePhys )
			{
				spawnPos = ltx.Position;
				spawnRot = rot;
			}
			else
			{
				var invRot = rot * lang.ToRotation().Inverse;
				spawnPos = ltx.Position - invRot * lpos;
				spawnRot = invRot;
			}
		}

		var go = new GameObject( true, "ZDroppedMag" ) { NetworkMode = NetworkMode.Never };
		go.Tags.Add( "effect" );
		go.Tags.Add( "debris" );
		go.WorldPosition = spawnPos;
		go.WorldRotation = spawnRot;

		// Visual child carries (lpos, lang) render offset matching cl_shells.lua:168-179 RenderOverride
		var visGo = dontChangePhys ? go : new GameObject( true, "ZDroppedMagVis" ) { Parent = go, NetworkMode = NetworkMode.Never };
		if ( !dontChangePhys )
		{
			visGo.LocalPosition = lpos;
			visGo.LocalRotation = lang.ToRotation();
		}

		if ( proxyKeep is not null )
		{
			var smr = visGo.AddComponent<SkinnedModelRenderer>();
			smr.UseAnimGraph = false;
			smr.RenderType = ModelRenderer.ShadowRenderType.On;
			var mdl = ZGModContent.GetModelOrFallback( res, null, l =>
			{
				if ( smr.IsValid() )
				{
					smr.Model = l;
					ZGModContent.FixMissingMaterials( smr, false, isWeapon: true );
					if ( !string.IsNullOrEmpty( magBgs ) ) ZGModContent.ApplyBodyGroups( smr, magBgs );
					ApplyProxyMagBoneMask( smr, proxyKeep );
				}
			}, out bool ok );
			if ( ok && mdl is not null )
			{
				smr.Model = mdl;
				ZGModContent.FixMissingMaterials( smr, false, isWeapon: true );
				if ( !string.IsNullOrEmpty( magBgs ) ) ZGModContent.ApplyBodyGroups( smr, magBgs );
				ApplyProxyMagBoneMask( smr, proxyKeep );
			}
		}
		else
		{
			var mr = visGo.AddComponent<ModelRenderer>();
			mr.RenderType = ModelRenderer.ShadowRenderType.On;
			var mdl = ZGModContent.GetModelOrFallback( res, null, l =>
			{
				if ( mr.IsValid() )
				{
					mr.Model = l;
					ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
					if ( !string.IsNullOrEmpty( magBgs ) ) ZGModContent.ApplyBodyGroups( mr, magBgs );
				}
			}, out bool ok );
			if ( ok && mdl is not null )
			{
				mr.Model = mdl;
				ZGModContent.FixMissingMaterials( mr, false, isWeapon: true );
				if ( !string.IsNullOrEmpty( magBgs ) ) ZGModContent.ApplyBodyGroups( mr, magBgs );
			}
		}

		var col = go.AddComponent<BoxCollider>();
		col.Scale = new Vector3( 2.6f, 0.4f, 9f );
		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = 10f;
		rb.Velocity = eye.Rotation * extraForce + ply.GetVelocity() * 1.1f;
		var angVelDeg = ev.AngVel != Vector3.Zero ? ev.AngVel : ZMath.VectorRand( -5f, 5f );
		rb.AngularVelocity = angVelDeg * (MathF.PI / 180f);
		go.AddComponent<ZDroppedMagCollider>();
		var life = go.AddComponent<ZAutoDestroy>();
		life.Lifetime = 10f;

		ActiveMags.Enqueue( go );
		while ( ActiveMags.Count > MaxMags )
		{
			var old = ActiveMags.Dequeue();
			if ( old.IsValid() ) old.Destroy();
		}
	}

	/// <summary>Evaluates .zanim + SlideAnim/ReloadSlideAnim + revolver drum + grenade bone visibility + FakeViewBobBone delta + exchange prop.</summary>
	private Transform[] EvaluateWeaponAnim( ZPlayer ply, ZWeaponDef def, ZWeaponItem item, Transform rootWorld )
	{
		if ( !_wepRenderer.IsValid() || _anim.Bank is null ) return null;

		// Return to idle when non-looping clip finishes (except empty lock, active reload/pump, grenade pull/ready/cook, NoIdleLoop already idle)
		bool holdingGrenadePull = def?.Category == ZWeaponCategory.Grenade
			&& (GrenadeReady || IsCookingGrenade || GrenadeSpoonReleased || GrenadePinReadyAt > 0f
				|| (!_anim.Reverse && (_lastPlayedAnimKey is "pullbackhigh" or "pullbacklow")));
		if ( def?.Category == ZWeaponCategory.Grenade && (GrenadeReady || IsCookingGrenade)
			&& _lastPlayedAnimKey is not ("pullbackhigh" or "pullbacklow" or "throw" or "lowthrow") )
		{
			PlayWeaponAnimKeyLocal( GrenadeLowThrow ? "pullbacklow" : "pullbackhigh", 0.01f, false, false, 0.04f, 0.01f );
		}
		// Per-tool active/idle TPIK sequence drivers (#454 #4: ducttape, extinguisher Mode 1, bow ADS)
		if ( def?.Id == "weapon_ducttape" )
		{
			if ( ply.NetInputAttack1 || ply.NetInputAttack2 )
			{
				if ( _anim.PauseUntil > Time.Now ) _anim.PauseUntil = 0f;
				if ( _anim.IsFinished || _anim.Current is null )
					_anim.Play( "start", 2.5f, true, false, 0.05f );
			}
			else
			{
				if ( _anim.Current is null || _anim.Cycle > 0.002f || _anim.PauseUntil <= Time.Now )
				{
					_anim.Play( "start", 0f, false, false, 0f, 0f );
					_anim.PauseUntil = Time.Now + 10f;
				}
			}
		}
		else if ( def?.Id == "weapon_hg_extinguisher" && (item?.ModeFlag ?? 0) != 0 )
		{
			bool spraying = IsExtinguisherSpraying || ply.NetInputAttack1 || ply.NetInputAttack2;
			if ( spraying )
			{
				if ( !string.Equals( _anim.CurrentName, "HoseSpray", StringComparison.OrdinalIgnoreCase ) )
					_anim.Play( "HoseSpray", 0.57f, true, false, 0.06f );
			}
			else if ( string.Equals( _anim.CurrentName, "HoseSpray", StringComparison.OrdinalIgnoreCase )
				|| (_anim.IsFinished && !string.Equals( _anim.CurrentName, "HoseIdle", StringComparison.OrdinalIgnoreCase )) )
			{
				_anim.Play( "HoseIdle", 0f, true, false, 0.08f );
			}
		}
		else if ( def?.Id == "weapon_hg_bow" )
		{
			bool aimingBow = ply.IsAiming && _lastPlayedAnimKey != "fire" && !IsReloading;
			if ( aimingBow )
			{
				if ( string.Equals( _anim.CurrentName, "Idle_to_Iron", StringComparison.OrdinalIgnoreCase ) )
				{
					if ( _anim.IsFinished )
						_anim.Play( "Iron_Idle_Stretched_Relaxed", 0f, true, false, 0.06f );
				}
				else if ( !string.Equals( _anim.CurrentName, "Iron_Idle_Stretched_Relaxed", StringComparison.OrdinalIgnoreCase ) )
				{
					_anim.Play( "Idle_to_Iron", 0.67f, false, false, 0.06f );
				}
			}
			else if ( string.Equals( _anim.CurrentName, "Idle_to_Iron", StringComparison.OrdinalIgnoreCase )
				|| string.Equals( _anim.CurrentName, "Iron_Idle_Stretched_Relaxed", StringComparison.OrdinalIgnoreCase ) )
			{
				_anim.Play( "Iron_to_Idle", 0.5f, false, false, 0.06f );
			}
			else if ( _anim.IsFinished && !IsReloading && !IsInspecting )
			{
				PlayIdleExact( 0.08f );
			}
		}
		else if ( _anim.IsFinished && !IsReloading && !IsShotgunReloadActive && !holdingGrenadePull && !IsInspecting && !_noIdleTriggered )
		{
			float idleBlend = _lastPlayedAnimKey is "attack" or "attack2" ? 0.14f : 0.08f;
			PlayIdleExact( idleBlend );
		}

		// Decay shoot anim multiplier (shooanim)
		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		_shootAnimVal = ZMath.LerpFT( 0.22f, _shootAnimVal, 0f, dt );

		// SlideAnim (DrawPost bolt/slide recoil + empty lock-back + ReloadSlideAnim during reload)
		if ( _rigExact?.SlideAnim is { } sl && !string.IsNullOrEmpty( sl.Bone ) )
		{
			bool emptyLock = sl.EmptyLock && item is not null && item.Clip <= 0 && !item.Chambered && !IsReloading;
			float amt = emptyLock ? 1.8f : _shootAnimVal;
			if ( IsReloading && _rigExact.ReloadSlideAnim is { Length: > 0 } rsa )
			{
				float dur = MathF.Max( ReloadDuration, 0.1f );
				float part = Math.Clamp( 1.15f - (GetReloadRemaining() - 0.05f) / dur, 0f, 1f );
				float f = part * (rsa.Length - 1);
				int i0 = Math.Clamp( (int)f, 0, rsa.Length - 1 );
				int i1 = Math.Min( i0 + 1, rsa.Length - 1 );
				amt = MathX.Lerp( rsa[i0], rsa[i1], f - i0 );
			}
			_anim.SetBonePosOffset( sl.Bone, sl.Axis * amt );
		}

		// Revolver cylinder bone rotation (weapon_revolver2.lua:498-502, weapon_revolver357.lua:255-259)
		if ( def?.Id is "weapon_revolver2" or "weapon_revolver357" )
		{
			if ( _lastShootRealTime > _lastDrumShotTime + 0.01f )
			{
				_lastDrumShotTime = _lastShootRealTime;
				_drumSpinTarget++;
			}
			int targetDrum = DrumRollCounter > 0 ? DrumRollCounter : _drumSpinTarget;
			_drumSpinAng = MathX.Lerp( _drumSpinAng, targetDrum, ZMath.LerpFrameTime( 0.2f, dt ) );
			if ( def.Id == "weapon_revolver2" )
				_anim.SetBoneRotOffset( "94", new Angles( -(360f / 6f) * _drumSpinAng, 0f, 0f ).ToRotation() );
			else
				_anim.SetBoneRotOffset( "43", new Angles( 0f, 0f, -(360f / 6f) * _drumSpinAng ).ToRotation() );
		}

		// Grenade bone visibility (exact ItemsBones per grenade model)
		if ( def?.Category == ZWeaponCategory.Grenade && _usingExactReal )
			ApplyGrenadeBoneVisibility( def.Id );

		// Safety trigger before EvaluateAndApply if non-melee path reached here with a pending hitstop (#522/#529/#534)
		TryConsumePendingMeleeHitstop( ply );

		var worldBones = _anim.EvaluateAndApply( _wepRenderer, rootWorld );
		TickAnimEvents( ply, def, _rigExact );
		bool exchangeReady = _usingExactReal && !string.IsNullOrEmpty( _curExact?.WorldModelExchange )
			&& _exchangeGo.IsValid() && _exchangeMr.IsValid() && _exchangeMr.Model is not null;
		bool hideForThrow = MeleeThrowHideWeapon;
		if ( _wepRenderer.SceneModel is not null )
		{
			// Hide base viewmodel whenever WorldModelExchange prop is loaded (zero DBL_MESH! on pipebomb/smokenade & all 32 exchange weapons)
			// or after a thrown melee weapon has left the hand (keeps TPIK follow-through arms visible!).
			_wepRenderer.SceneModel.RenderingEnabled = !hideForThrow && !exchangeReady;
		}

		// Sync WorldModelExchange prop (custom knife / hammer / pipebomb / smokenade / TPIK food) to BaseBone with enforced WorldScale every frame!
		if ( _exchangeGo.IsValid() && _curExact is not null )
		{
			bool showExchange = !hideForThrow
				&& (def?.Category != ZWeaponCategory.Grenade || GrenadeShowBody)
				&& _exchangeMr.IsValid() && _exchangeMr.Model is not null;
			_exchangeGo.Enabled = showExchange;
			float exSc = _curExact.ModelScale > 0.05f ? _curExact.ModelScale : 1f;
			_exchangeGo.WorldScale = exSc;
			int bb = _curExact.BaseBone >= 0 ? _curExact.BaseBone : 1;
			if ( showExchange && (_anim.TryGetBoneWorld( bb.ToString(), out var btx )
				|| _anim.TryGetBoneWorld( _curExact.SetRH ? "ValveBiped.Bip01_R_Hand" : "ValveBiped.Bip01_L_Hand", out btx )) )
			{
				var wPos = _curExact.WeaponPos;
				var wAng = _curExact.WeaponAng;
				if ( def?.Id == "weapon_hammer" )
				{
					// Exact weapon_hammer.lua:89-116 dynamic Mode 1 blunt vs Mode 2 claw lerp
					bool clawMode = (item?.ModeFlag ?? 0) != 0;
					var targetPos = clawMode ? new Vector3( 0.7f, -0.5f, -12f ) : new Vector3( -2f, 4.5f, -11f );
					var targetAng = clawMode ? new Angles( -15f, 90f, 96f ) : new Angles( 14f, -90f, 90f );
					_hammerWepPos = ZMath.LerpVectorFT( 0.4f, _hammerWepPos, targetPos, dt );
					_hammerWepAng = ZMath.LerpAngleFT( 0.3f, _hammerWepAng, targetAng, dt );
					wPos = _hammerWepPos;
					wAng = _hammerWepAng;
				}
				var wt = btx.WithScale( 1f ).ToWorld( new Transform( wPos, wAng.ToRotation() ) );
				_exchangeGo.WorldPosition = wt.Position;
				_exchangeGo.WorldRotation = wt.Rotation;
			}
		}

		// FakeViewBobBone delta -> ViewPunch / ViewPunch2 (sh_worldmodel.lua:353-375, weapon_melee.lua:551, weapon_tpik_base.lua:248)
		if ( ply.IsLocalHuman && (_usingExactFake || _usingExactReal) && _rigExact is not null )
		{
			bool isMelee = def?.Category == ZWeaponCategory.Melee || string.Equals( _rigExact.Base, "weapon_melee", StringComparison.OrdinalIgnoreCase );
			bool isTpik = _usingExactReal && !isMelee;
			string camBone = !string.IsNullOrEmpty( _rigExact.FakeViewBobBone )
				? _rigExact.FakeViewBobBone
				: (isTpik ? "Camera_animated" : (_rigExact.FakeVPShouldUseHand ? "ValveBiped.Bip01_R_Hand" : "Weapon"));
			string baseBone = !string.IsNullOrEmpty( _rigExact.FakeViewBobBaseBone ) ? _rigExact.FakeViewBobBaseBone : "0";
			if ( !_anim.TryGetBoneWorld( camBone, out var cTx ) )
				_anim.TryGetBoneWorld( "ValveBiped.Bip01_R_Hand", out cTx );
			bool hasRef = isMelee;
			Rotation refRot = ply.LocalEyeAngles.ToRotation();
			if ( !isMelee && _anim.TryGetBoneWorld( baseBone, out var bTx ) )
			{
				refRot = bTx.Rotation;
				hasRef = true;
			}
			if ( cTx.Scale.x > 0.001f && hasRef )
			{
				var relAng = (refRot.Inverse * cTx.Rotation).Angles();
				if ( _hasOldViewBob && _lastViewBobSeq == _anim.CurrentName )
				{
					var diff = new Angles(
						ZMath.AngleDifference( _oldViewBobAng.pitch, relAng.pitch ),
						ZMath.AngleDifference( _oldViewBobAng.yaw, relAng.yaw ),
						ZMath.AngleDifference( _oldViewBobAng.roll, relAng.roll ) );
					// Guard against large animation pops
					if ( MathF.Abs( diff.pitch ) < 18f && MathF.Abs( diff.yaw ) < 18f && MathF.Abs( diff.roll ) < 18f )
					{
						// Exact #109 fix: allow negative ViewPunchDiv (e.g. weapon_hg_machete = -50f)
						float div = MathF.Abs( _rigExact.ViewPunchDiv ) > 0.01f
							? _rigExact.ViewPunchDiv
							: (def?.IsFirearm == true ? 50f : (isMelee ? 120f : 100f));
						var punch = diff * (1f / div);
						if ( def?.IsFirearm == true )
						{
							ply.AddGunPunch( punch * -1f );
							ply.AddCameraPunch( punch );
						}
						else
						{
							ply.AddCameraPunch( punch );
						}
					}
				}
				_oldViewBobAng = relAng;
				_hasOldViewBob = true;
				_lastViewBobSeq = _anim.CurrentName;
			}
		}

		return worldBones;
	}

	private static Vector3 SampleKeyVec( ZLegacyKeyVec[] keys, float t, bool wasEmpty, out string marker )
	{
		marker = null;
		if ( keys is null || keys.Length == 0 ) return Vector3.Zero;
		if ( keys.Length == 1 ) return string.IsNullOrEmpty( keys[0].Marker ) ? keys[0].Value : Vector3.Zero;
		float f = Math.Clamp( t, 0f, 1f ) * (keys.Length - 1);
		int i0 = Math.Clamp( (int)f, 0, keys.Length - 1 );
		int i1 = Math.Min( i0 + 1, keys.Length - 1 );
		float frac = EaseInOutQuad( f - i0 );

		// Exact sh_reload.lua:256-313: handle string markers ("fastreload", "reloadend", "removemag", "returnmag") without snapping to (0,0,0)!
		string m0 = keys[i0].Marker;
		string m1 = keys[i1].Marker;
		if ( !string.IsNullOrEmpty( m0 ) ) marker = m0;
		else if ( !string.IsNullOrEmpty( m1 ) ) marker = m1;

		if ( (m0 == "fastreload" || m1 == "fastreload") && !wasEmpty ) return Vector3.Zero;
		if ( m0 == "reloadend" || m1 == "reloadend" ) return Vector3.Zero;

		Vector3 v0 = keys[i0].Value;
		Vector3 v1 = keys[i1].Value;
		if ( !string.IsNullOrEmpty( m0 ) )
		{
			// Find nearest previous non-marker vector
			v0 = Vector3.Zero;
			for ( int j = i0 - 1; j >= 0; j-- )
				if ( string.IsNullOrEmpty( keys[j].Marker ) ) { v0 = keys[j].Value; break; }
		}
		if ( !string.IsNullOrEmpty( m1 ) )
		{
			// Find nearest next non-marker vector (or fall back to v0)
			v1 = v0;
			for ( int j = i1 + 1; j < keys.Length; j++ )
				if ( string.IsNullOrEmpty( keys[j].Marker ) ) { v1 = keys[j].Value; break; }
		}
		return Vector3.Lerp( v0, v1, frac );
	}

	private void ApplyProceduralMagMarker( string weaponId, string marker )
	{
		if ( string.IsNullOrEmpty( marker ) || !_wepRenderer.IsValid() ) return;
		bool isRemove = marker == "removemag";
		bool isReturn = marker == "returnmag";
		if ( !isRemove && !isReturn ) return;

		if ( _rigExact?.ProceduralMagMethod is { } method )
		{
			int id = _rigExact.ProceduralMagID ?? 1;
			int val = isRemove ? (_rigExact.ProceduralMagRemove ?? 1) : (_rigExact.ProceduralMagReturn ?? 0);
			if ( method == 0 )
				_wepRenderer.SetBodyGroup( id, val );
			else if ( method == 1 )
				ZGModContent.ApplyBodyGroups( _wepRenderer, isRemove ? "1111" : "0000" );
			else if ( method == 2 )
				_wepRenderer.SetMaterial( isRemove ? ZGModContent.GetInvisibleMaterial() : null, id );
			return;
		}
		if ( weaponId == "weapon_draco" )
		{
			if ( _wepRenderer.Model?.Parts?.Get( "Magazine" ) is not null )
				_wepRenderer.SetBodyGroup( "Magazine", isRemove ? 0 : 1 );
			else
				_wepRenderer.SetBodyGroup( 1, isRemove ? 0 : 1 );
		}
	}

	private static Angles SampleKeyAng( ZLegacyKeyAng[] keys, float t )
	{
		if ( keys is null || keys.Length == 0 ) return Angles.Zero;
		if ( keys.Length == 1 ) return keys[0].Value;
		float f = Math.Clamp( t, 0f, 1f ) * (keys.Length - 1);
		int i0 = Math.Clamp( (int)f, 0, keys.Length - 1 );
		int i1 = Math.Min( i0 + 1, keys.Length - 1 );
		return ZMath.SlerpAngles( keys[i0].Value, keys[i1].Value, EaseInOutQuad( f - i0 ) );
	}

	private bool TryComputeHolsteredTransform( ZPlayer ply, ZWeaponExact ex, bool isFakeModel, out Vector3 outPos, out Angles outAng )
	{
		outPos = Vector3.Zero;
		outAng = Angles.Zero;
		if ( !ply.IsValid() || ex is null ) return false;
		string bone = !string.IsNullOrEmpty( ex.HolsteredBone ) ? ex.HolsteredBone : "ValveBiped.Bip01_Spine2";
		if ( !ply.TryGetBoneWorld( bone, out var bt, out _ ) ) return false;
		bool hasCustomHolster = ex.HolsteredPos != Vector3.Zero || ex.HolsteredAng != Angles.Zero;
		var hPos = hasCustomHolster ? ex.HolsteredPos : new Vector3( 5f, 8f, -4f );
		var hAng = hasCustomHolster ? ex.HolsteredAng : new Angles( 210f, 0f, 180f );
		var (dPos, dAng) = ZMath.LocalToWorld( hPos, hAng, bt.Position, bt.Rotation.Angles() );
		var (wPos, wAng) = ZMath.LocalToWorld( ex.WorldPos, ex.WorldAng, dPos, dAng );
		if ( isFakeModel )
			(wPos, wAng) = ZMath.LocalToWorld( ex.FakePos, ex.FakeAng, wPos, wAng );
		outPos = wPos;
		outAng = wAng;
		return true;
	}

	private static bool IsStockCssOrHl2WeaponPath( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return false;
		string p = path.Replace( '\\', '/' );
		return p.StartsWith( "mount://css/", StringComparison.OrdinalIgnoreCase )
			|| p.StartsWith( "mount://hl2/", StringComparison.OrdinalIgnoreCase );
	}

	private static string ResolveHolsteredModelPath( ZWeaponExact ex, ZGModWeaponAsset asset )
	{
		// 1. Prefer authentic Z-City GMA model (matching held weapon 100%, never stock 2004 CS:S/HL2 placeholder; #548)
		if ( !string.IsNullOrEmpty( asset?.Model ) && !IsStockCssOrHl2WeaponPath( asset.Model ) )
		{
			var r = ZGModContent.ResolvePath( asset.Model );
			if ( !string.IsNullOrEmpty( r ) && !IsStockCssOrHl2WeaponPath( r ) ) return r;
		}
		if ( !string.IsNullOrEmpty( ex?.WorldModelFake ) )
		{
			var r = ZGModContent.ResolvePath( "mount://gmod/" + ex.WorldModelFake + ".vmdl" );
			if ( !string.IsNullOrEmpty( r ) ) return r;
		}
		if ( !string.IsNullOrEmpty( asset?.DropModel ) && !IsStockCssOrHl2WeaponPath( asset.DropModel ) )
		{
			var r = ZGModContent.ResolvePath( asset.DropModel );
			if ( !string.IsNullOrEmpty( r ) && !IsStockCssOrHl2WeaponPath( r ) ) return r;
		}
		if ( !string.IsNullOrEmpty( ex?.WorldModel ) )
		{
			var r = ZGModContent.ResolvePath( "mount://gmod/" + ex.WorldModel + ".vmdl" );
			if ( !string.IsNullOrEmpty( r ) ) return r;
		}

		// 2. Fallback to HL2/CS:S ONLY for authentic HL2 weapons or rigs with no GMA model at all
		if ( !string.IsNullOrEmpty( asset?.DropModel ) )
		{
			var r = ZGModContent.ResolvePath( asset.DropModel );
			if ( !string.IsNullOrEmpty( r ) ) return r;
		}
		if ( !string.IsNullOrEmpty( asset?.Model ) )
		{
			var r = ZGModContent.ResolvePath( asset.Model );
			if ( !string.IsNullOrEmpty( r ) ) return r;
		}
		if ( !string.IsNullOrEmpty( ex?.WorldModel ) )
		{
			return ZGModContent.ResolvePath( "mount://hl2/" + ex.WorldModel + ".vmdl" )
				?? ZGModContent.ResolvePath( "mount://css/" + ex.WorldModel + ".vmdl" );
		}
		return null;
	}

	private static bool TryApplyHolsteredStaticPose( SkinnedModelRenderer smr, Model mdl, string mp, ZWeaponExact rigEx, ZGModWeaponAsset asset, float scale, bool isFakeMdl, bool isSubstituted )
	{
		if ( !smr.IsValid() || mdl is null ) return true;
		bool needsPose = isFakeMdl
			|| (rigEx?.HiddenBones is { Length: > 0 })
			|| (rigEx is { MagIndex: >= 0 })
			|| (!isSubstituted && !string.IsNullOrEmpty( asset?.HideBone ));
		if ( !needsPose ) return true;
		if ( smr.SceneModel is null ) return false; // Retry once SceneModel is initialized on next frame

		var tempAnim = new ZAnimPlayer();
		if ( !tempAnim.Bind( mdl, mp ) ) return true;

		if ( rigEx?.HiddenBones is { Length: > 0 } hb )
			foreach ( var b in hb ) tempAnim.SetBoneHidden( RemapSubstitutedBoneForPath( mp, isSubstituted, b ), true );
		if ( rigEx is { MagIndex: >= 0 } )
			tempAnim.SetBoneHidden( RemapSubstitutedBoneForPath( mp, isSubstituted, rigEx.MagIndex.ToString() ), true );
		if ( !isSubstituted && !string.IsNullOrEmpty( asset?.HideBone ) )
			tempAnim.SetBoneHidden( asset.HideBone, true );

		// Apply exact idle/base_idle pose ONCE via persistent model-local SetBoneOverride (zero per-frame cost, zero A-pose magazines/bolts)
		bool played = false;
		if ( rigEx?.AnimList is not null && rigEx.AnimList.TryGetValue( "idle", out var idleName ) )
		{
			if ( idleName.Equals( "idle", StringComparison.OrdinalIgnoreCase ) && tempAnim.Bank.SeqByName.TryGetValue( "base_idle", out var bi ) )
				played = tempAnim.Play( bi, 0f, false, false, 0f );
			else
				played = tempAnim.Play( idleName, 0f, false, false, 0f );
		}
		if ( !played )
		{
			var s = tempAnim.Bank.FindFirstMatching( "base_idle", "idle", "idle01", "idle1", "anim_idle", "idle_empty", "ref" )
				?? (tempAnim.Bank.Sequences.Length > 0 ? tempAnim.Bank.Sequences[0] : null);
			if ( s is not null ) tempAnim.Play( s, 0f, false, false, 0f );
		}
		tempAnim.EvaluateAndApply( smr, global::Transform.Zero.WithScale( scale ), explicitCycle: 0f );
		return true;
	}

	private static bool ApplyHolsteredModelVisuals( SkinnedModelRenderer smr, Model mdl, string mp, ZWeaponExact rigEx, ZGModWeaponAsset asset, float scale, bool isFakeMdl, bool isSubstituted )
	{
		if ( !smr.IsValid() || mdl is null ) return false;
		smr.Model = mdl;
		if ( isFakeMdl || !string.IsNullOrEmpty( rigEx?.FakeBodyGroups ) )
			ZGModContent.ResetBodyGroups( smr );
		if ( asset is not null )
			ZGModContent.ApplyWeaponVisuals( smr, asset, applyBodyGroups: !isSubstituted );
		else
			ZGModContent.FixMissingMaterials( smr, false, isWeapon: true );
		if ( !string.IsNullOrEmpty( rigEx?.FakeBodyGroups ) )
			ZGModContent.ApplyBodyGroups( smr, rigEx.FakeBodyGroups );
		if ( (asset is null || asset.Skin <= 0) && rigEx is { Skin: > 0 } )
			smr.MaterialGroup = rigEx.Skin.ToString();
		return TryApplyHolsteredStaticPose( smr, mdl, mp, rigEx, asset, scale, isFakeMdl, isSubstituted );
	}

	/// <summary>Stowed holstered weapons on Spine2 / R_Thigh in 1P, 3P &amp; Faked (sh_worldmodel.lua:676-780).</summary>
	public void UpdateHolsteredWeapons( ZPlayer ply )
	{
		if ( Application.IsDedicatedServer || !ply.IsValid() ) return;
		var inv = ply.Inventory;
		if ( inv.IsValid() ) inv.EnsureClientSynced();
		bool alive = ply.Organism?.Alive ?? false;
		bool hideAll = !alive || !inv.IsValid();
		string activeId = inv?.ActiveWeaponId ?? "";

		// Prevent stowed chest/back holstered weapons from clipping into 1P camera & blocking ADS while preserving 1P ground shadows & full 3P/remote visibility (matches ZPlayer.UpdateArmorProps)
		bool faked = ply.Fake?.IsFaked == true;
		bool goPro = ZConVars.GoProMode && ZConVars.AllowGoPro;
		bool tpActive = ZConVars.ThirdPerson && ply.ThirdPersonAimLerp > 0.9f;
		bool tpFake = (ZConVars.ThirdPerson || ZConVars.RagdollCombat) && !ZConVars.FirstPersonRagdoll && ply.ThirdPersonAimLerp > 0.9f;
		bool isSpecFp = ZSpectator.LocalFirstPersonTarget == ply;
		bool isTrueFp = (isSpecFp || (ply.IsLocalHuman && !tpActive && !goPro)) && !faked;
		bool isFakeFp = (isSpecFp || (ply.IsLocalHuman && !tpFake && !goPro)) && faked;
		var holsterRenderType = (isTrueFp || isFakeFp)
			? ModelRenderer.ShadowRenderType.ShadowsOnly
			: ModelRenderer.ShadowRenderType.Off;

		int invRev = inv.IsValid() ? inv.Revision : -1;
		if ( invRev != _lastHolsterInvRev || activeId != _lastHolsterActiveId || hideAll != _lastHolsterHideAll )
		{
			_lastHolsterInvRev = invRev;
			_lastHolsterActiveId = activeId;
			_lastHolsterHideAll = hideAll;
			_holsterWantBuf.Clear();
			if ( !hideAll )
			{
				for ( int i = 0; i < inv.Items.Count; i++ )
				{
					var it = inv.Items[i];
					if ( it is null || it.WeaponId == activeId ) continue;
					var d = ZWeaponDatabase.Get( it.WeaponId );
					if ( d is null || !d.IsFirearm ) continue;
					ZWeaponExactData.TryGet( d.Id, out var ex );
					if ( ex is { ShouldntDrawHolstered: true } ) continue;
					_holsterWantBuf.Add( d.Id );
					if ( !_holstered.ContainsKey( d.Id ) )
					{
						var asset = ZGModContent.GetWeaponAsset( d.Id );
						string mp = ResolveHolsteredModelPath( ex, asset );
						if ( string.IsNullOrEmpty( mp ) ) continue;

						bool resolvedFake = false;
						var rigEx = ResolveRigExact( d.Id, mp, out resolvedFake, out _, out _ ) ?? ex;
						bool isFakeMdl = resolvedFake;
						bool isSubstituted = rigEx is not null && ex is not null && !ReferenceEquals( rigEx, ex );
						var holsterEx = ex ?? rigEx;

						float exSc = isFakeMdl ? (rigEx?.FakeScale ?? 1f) : (rigEx?.ModelScale ?? 1f);
						float aSc = asset?.Scale > 0.05f ? asset.Scale : 1f;
						float hScale = MathF.Abs( exSc - 1f ) > 0.01f ? exSc : aSc;

						var go = new GameObject( true, $"Holstered_{d.Id}" ) { Parent = ply.GameObject, NetworkMode = NetworkMode.Never };
						go.Tags.Add( "weapon" );
						if ( ply.IsLocalHuman ) go.Tags.Add( "localweapon" );
						go.WorldScale = hScale;
						var smr = go.AddComponent<SkinnedModelRenderer>();
						smr.UseAnimGraph = false;
						smr.RenderType = holsterRenderType;

						string widKey = d.Id;
						bool poseApplied = false;
						var m = ZGModContent.GetModelOrFallback( mp, null, l =>
						{
							if ( smr.IsValid() )
							{
								bool applied = ApplyHolsteredModelVisuals( smr, l, mp, rigEx, asset, hScale, isFakeMdl, isSubstituted );
								if ( _holstered.TryGetValue( widKey, out var cur ) && cur.Smr == smr )
									cur.PoseApplied = applied;
							}
						}, out bool ok );
						if ( ok && m is not null )
							poseApplied = ApplyHolsteredModelVisuals( smr, m, mp, rigEx, asset, hScale, isFakeMdl, isSubstituted );

						bool startHolsterLerp = d.Id == _holsterAnimPrevId && Time.Now - _holsterAnimCapturedAt < 0.25f;
						_holstered[d.Id] = new HolsteredEntry
						{
							Go = go,
							Smr = smr,
							HolsterEx = holsterEx,
							RigEx = rigEx,
							Asset = asset,
							ModelPath = mp,
							Scale = hScale,
							Sway = Angles.Zero,
							IsFakeModel = isFakeMdl,
							IsSubstituted = isSubstituted,
							PoseApplied = poseApplied,
							HolsterLerpStart = startHolsterLerp ? Time.Now : 0f,
							HolsterLerpDur = startHolsterLerp ? 0.34f : 0f,
							HolsterStartPos = startHolsterLerp ? _holsterAnimStartPos : Vector3.Zero,
							HolsterStartAng = startHolsterLerp ? _holsterAnimStartAng : Angles.Zero
						};
					}
				}
			}

			// Remove unequipped (zero-alloc scratch buffer)
			_holsterRemBuf.Clear();
			foreach ( var k in _holstered.Keys )
				if ( !_holsterWantBuf.Contains( k ) ) _holsterRemBuf.Add( k );
			for ( int i = 0; i < _holsterRemBuf.Count; i++ )
			{
				var rk = _holsterRemBuf[i];
				if ( _holstered[rk].Go.IsValid() ) _holstered[rk].Go.Destroy();
				_holstered.Remove( rk );
			}
		}

		if ( _holstered.Count == 0 ) return;
		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		float swayDt = MathF.Abs( Time.Now - _lastHolsterSwayTime ) > 0.0001f ? dt : 0f;
		_lastHolsterSwayTime = Time.Now;
		var vel = ply.GetVelocity();
		var eyeYawRot = new Angles( 0f, (ply.IsLocalHuman ? ply.LocalEyeAngles : ply.SyncedEyeAngles).yaw, 0f ).ToRotation();
		float dotFwd = Vector3.Dot( vel, eyeYawRot.Forward );
		float dotRight = Vector3.Dot( vel, eyeYawRot.Right );
		var targetSway = new Angles(
			Math.Clamp( dotRight / 3f, -10f, 10f ),
			Math.Clamp( -dotFwd / 3f, -1f, 10f ) + MathF.Abs( Math.Clamp( dotRight, -3f, 3f ) ),
			0f );

		int spine2SlotIdx = 0;
		foreach ( var kv in _holstered )
		{
			var entry = kv.Value;
			if ( !entry.Go.IsValid() ) continue;
			if ( entry.Smr.IsValid() ) entry.Smr.RenderType = holsterRenderType;
			if ( !entry.PoseApplied && entry.Smr.IsValid() && entry.Smr.Model is not null && entry.Smr.SceneModel is not null )
			{
				entry.PoseApplied = TryApplyHolsteredStaticPose( entry.Smr, entry.Smr.Model, entry.ModelPath, entry.RigEx, entry.Asset, entry.Scale, entry.IsFakeModel, entry.IsSubstituted );
			}
			string bone = !string.IsNullOrEmpty( entry.HolsterEx?.HolsteredBone ) ? entry.HolsterEx.HolsteredBone : "ValveBiped.Bip01_Spine2";
			if ( ply.TryGetBoneWorld( bone, out var bt, out _ ) )
			{
				var sway = swayDt > 0f ? ZMath.LerpAngleFT( 0.05f, entry.Sway, targetSway, swayDt ) : entry.Sway;
				var hEx = entry.HolsterEx;
				var rEx = entry.RigEx ?? hEx;
				bool hasCustomHolster = hEx is not null && (hEx.HolsteredPos != Vector3.Zero || hEx.HolsteredAng != Angles.Zero);
				var hPos = hasCustomHolster ? hEx.HolsteredPos : new Vector3( 5f, 8f, -4f );
				var hAng = hasCustomHolster ? hEx.HolsteredAng : new Angles( 210f, 0f, 180f );
				// Slight per-rifle layering offset on Spine2 so 2+ back-slung firearms never Z-fight (#438 #7)
				if ( ZBoneUtil.NameEquals( bone, "ValveBiped.Bip01_Spine2" ) )
				{
					if ( spine2SlotIdx > 0 )
					{
						int stack = Math.Min( spine2SlotIdx, 3 );
						hPos += new Vector3( -1.6f * stack, 2.2f * stack, 1.4f * stack );
						hAng += new Angles( 5f * stack, 0f, -4f * stack );
					}
					spine2SlotIdx++;
				}
				var (dPos, dAng) = ZMath.LocalToWorld( hPos, hAng, bt.Position, bt.Rotation.Angles() );
				var dRot = Rotation.FromAxis( eyeYawRot.Forward, sway.pitch ) * Rotation.FromAxis( eyeYawRot.Right, sway.yaw ) * dAng.ToRotation();
				var wPosOff = rEx?.WorldPos ?? Vector3.Zero;
				var wAngOff = rEx?.WorldAng ?? Angles.Zero;
				var (wPos, wAng) = ZMath.LocalToWorld( wPosOff, wAngOff, dPos, dRot.Angles() );
				if ( entry.IsFakeModel && rEx is not null )
					(wPos, wAng) = ZMath.LocalToWorld( rEx.FakePos, rEx.FakeAng, wPos, wAng );
				var outPos = wPos;
				var outAng = wAng;
				if ( entry.HolsterLerpDur > 0.01f )
				{
					float ht = Math.Clamp( (Time.Now - entry.HolsterLerpStart) / entry.HolsterLerpDur, 0f, 1f );
					if ( ht >= 1f ) entry.HolsterLerpDur = 0f;
					else
					{
						float he = EaseInOutExpo( ht );
						outPos = Vector3.Lerp( entry.HolsterStartPos, wPos, he );
						outAng = ZMath.SlerpAngles( entry.HolsterStartAng, wAng, he );
					}
				}
				entry.Go.WorldPosition = outPos;
				entry.Go.WorldRotation = outAng.ToRotation();
				entry.Go.Enabled = entry.Smr.Model is not null;
				entry.Sway = sway;
			}
			else
			{
				entry.Go.Enabled = false;
			}
		}
	}

	private void DestroyHolsteredAndExchange()
	{
		if ( _exchangeGo.IsValid() ) _exchangeGo.Destroy();
		_exchangeGo = null; _exchangeMr = null;
		if ( _knuckleGo.IsValid() ) _knuckleGo.Destroy();
		_knuckleGo = null; _knuckleMr = null;
		if ( _laserDotGo.IsValid() ) _laserDotGo.Destroy();
		_laserDotGo = null; _laserDotLine = null;
		if ( _laserBeamGo.IsValid() ) _laserBeamGo.Destroy();
		_laserBeamGo = null; _laserBeamLine = null;
		if ( _laserGlareGo.IsValid() ) _laserGlareGo.Destroy();
		_laserGlareGo = null; _laserGlareLine = null;
		foreach ( var e in _holstered.Values )
			if ( e.Go.IsValid() ) e.Go.Destroy();
		_holstered.Clear();
		_lastHolsterInvRev = -1;
		_lastHolsterActiveId = "";
		_lastHolsterHideAll = true;
	}

	/// <summary>Starts a ZManip left-hand interaction/door/gesture overlay from baked c_zmanip*.zanim banks (cl_zmanip.lua:60-163).</summary>
	public void TryPlayZManip( string seqName, bool reverse = false, float durationOverride = 0f )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( seqName ) ) return;
		string key = seqName.Trim().ToLowerInvariant();
		string modelPath = key switch
		{
			"usedoor" or "door_open_forward" or "door_open_back" => "models/zmanip/c_zmanipusedoor.mdl",
			"swimforward" or "swimleft" => "models/zmanip/c_zmanipgestures.mdl",
			_ => "models/zmanip/c_zmanipinteract.mdl"
		};
		var bank = ZAnimBank.GetForModel( modelPath )
			?? ZAnimBank.GetForModel( "models/zmanip/c_zmanipinteract.mdl" )
			?? ZAnimBank.GetForModel( "models/zmanip/c_zmanipusedoor.mdl" )
			?? ZAnimBank.GetForModel( "models/zmanip/c_zmanipgestures.mdl" );
		if ( bank is null ) return;
		var seq = bank.FindFirstMatching( key, "interact", "use", "usedoor", "swimforward" );
		if ( seq is null ) return;

		float defaultDur = key switch
		{
			"flipoff" or "door_open_forward" or "door_open_back" => 1.2f,
			"visordown" => 1.4f,
			"okayhand" => 2.0f,
			"fuckyou" or "thump_up" => 2.2f,
			"point" => 3.0f,
			_ => MathF.Max( seq.Duration, 0.45f )
		};
		_zmanipBank = bank;
		_zmanipSeq = seq;
		_zmanipStart = Time.Now;
		_zmanipDur = durationOverride > 0.05f ? durationOverride : defaultDur;
		_zmanipEndTime = _zmanipStart + _zmanipDur;
		_zmanipReverse = reverse;
		_hasZManipOldAng = false;
		_zmanipPosAdjust = key switch
		{
			"flipoff" => new Vector3( -4f, 4f, 0f ),
			"visordown" => new Vector3( 7f, 1f, 1f ),
			"door_open_forward" or "door_open_back" => new Vector3( 7f, 0f, 3f ),
			"fuckyou" => new Vector3( 6f, 2f, 1f ),
			"thump_up" => new Vector3( 5f, 2f, 1f ),
			_ => Vector3.Zero
		};
		(_zmanipPitchMin, _zmanipPitchMax) = key switch
		{
			"interact" => (-75f, 65f),
			"visordown" => (-75f, 35f),
			"door_open_forward" or "door_open_back" => (-12f, 12f),
			"fuckyou" or "point" or "thump_up" => (-55f, 55f),
			_ => (-89f, 89f)
		};

		if ( Time.Now >= _zmanipNextFoley && Player.IsValid() )
		{
			_zmanipNextFoley = Time.Now + _zmanipDur;
			PlayRawSourceSound( $"player/clothes_generic_foley_0{Game.Random.Int( 1, 5 )}.wav", Player.GetEyeTransform().Position, 0.35f, 1f );
		}
	}

	/// <summary>Evaluates active ZManip left-hand TPIK &amp; animated fingers with InOutSine blend-in/out (cl_zmanip.lua:182-317).</summary>
	private void ApplyZManipOverlay( ZPlayer ply, ZValveBipedRetarget ret, bool isLocal )
	{
		if ( _zmanipBank is null || _zmanipSeq is null || Time.Now >= _zmanipEndTime )
		{
			_zmanipBank = null;
			_zmanipSeq = null;
			_hasZManipOldAng = false;
			return;
		}
		if ( !ret.IsValid() || !ply.HasGModBody || HasPinnedCarry || _grabbedBody.IsValid() || SyncedCarryActive
			|| (ply.Organism?.LArmAmputated ?? false) || (ply.Organism?.Handcuffed ?? false) )
			return;
		if ( !_zmanipBank.BoneByName.TryGetValue( "ValveBiped.Bip01_L_Hand", out int lIdx )
			&& !_zmanipBank.BoneByName.TryGetValue( "ValveBiped_Bip01_L_Hand", out lIdx ) )
			return;

		float t = Math.Clamp( (Time.Now - _zmanipStart) / MathF.Max( _zmanipDur, 0.05f ), 0f, 1f );
		var eyeAng = isLocal ? ply.LocalEyeAngles : ply.SyncedEyeAngles;
		var eyePos = ply.GetHgEyePos( eyeAng );
		var er = eyeAng.ToRotation();
		var pos = eyePos + er.Forward * (-5f - t / 1.5f) + er.Right * (-1f + t * 0.5f)
			+ er.Forward * _zmanipPosAdjust.x + er.Right * _zmanipPosAdjust.y + er.Up * _zmanipPosAdjust.z;
		var rootAng = eyeAng;
		rootAng.pitch = Math.Clamp( ZMath.NormalizeAngle( rootAng.pitch ), _zmanipPitchMin, _zmanipPitchMax );
		var rootRot = rootAng.ToRotation();

		int nb = _zmanipBank.Bones.Length;
		if ( _zmanipLocalPos.Length != nb )
		{
			_zmanipLocalPos = new Vector3[nb];
			_zmanipLocalRot = new Rotation[nb];
			_zmanipModelPos = new Vector3[nb];
			_zmanipModelRot = new Rotation[nb];
		}
		_zmanipBank.ResetBuffersToBind( _zmanipLocalPos, _zmanipLocalRot );
		float cycle = _zmanipReverse ? (1f - t) : t;
		_zmanipBank.SampleSequenceInto( _zmanipSeq, cycle, _zmanipLocalPos, _zmanipLocalRot, 1f );
		for ( int i = 0; i < nb; i++ )
		{
			int p = _zmanipBank.Bones[i].Parent;
			if ( p >= 0 && p < i )
			{
				_zmanipModelPos[i] = _zmanipModelPos[p] + _zmanipModelRot[p] * _zmanipLocalPos[i];
				_zmanipModelRot[i] = _zmanipModelRot[p] * _zmanipLocalRot[i];
			}
			else
			{
				_zmanipModelPos[i] = _zmanipLocalPos[i];
				_zmanipModelRot[i] = _zmanipLocalRot[i];
			}
		}

		Vector3 lhPos = pos + rootRot * _zmanipModelPos[lIdx];
		lhPos = new Vector3(
			Math.Clamp( lhPos.x, pos.x - 38f, pos.x + 38f ),
			Math.Clamp( lhPos.y, pos.y - 38f, pos.y + 38f ),
			Math.Clamp( lhPos.z, pos.z - 38f, pos.z + 38f ) );
		Rotation lhRot = (rootRot * _zmanipModelRot[lIdx]).Normal;

		if ( isLocal )
		{
			var (_, gAng) = ZMath.WorldToLocal( Vector3.Zero, lhRot.Angles(), pos, rootAng );
			if ( _hasZManipOldAng )
				ply.AddCameraPunch( (_zmanipOldHandAng - gAng) / 250f );
			_zmanipOldHandAng = gAng;
			_hasZManipOldAng = true;
		}

		float edge = t < 0.25f ? (0.25f - t) * 4f : MathF.Max( 0f, t - 0.75f ) * 4f;
		float blendBack = ZMath.InOutSine( Math.Clamp( edge, 0f, 1f ) );
		var targetTx = new Transform( lhPos, lhRot );
		if ( blendBack > 0.001f )
		{
			Transform baseLh = global::Transform.Zero;
			bool hasBase = ret.LeftIkEnabled && ret.LeftHandWorld.Scale.x > 0.01f;
			if ( hasBase ) baseLh = ret.LeftHandWorld;
			else hasBase = ret.TryGetValveBoneWorld( "ValveBiped.Bip01_L_Hand", out baseLh );
			if ( hasBase )
				targetTx = global::Transform.Lerp( targetTx, baseLh.WithScale( 1f ), blendBack, true );
		}

		ret.LeftIkEnabled = true;
		ret.LeftHandWorld = targetTx;
		ret.HoldPoseL = "";
		// Independent left-only finger bank slot so ZManip works alongside TPIK weapons & fists without clobbering right hand (#454 #6, #466)
		ret.SetLeftFingerBankPose( _zmanipBank, _zmanipModelPos, _zmanipModelRot );
	}
}

/// <summary>Exact cl_shells.lua:225-229 dropped magazine metal clatter on impact (speed &gt; 100 HU/s).</summary>
public sealed class ZDroppedMagCollider : Component, Component.ICollisionListener
{
	private float _nextClatter;

	public void OnCollisionStart( Collision collision )
	{
		if ( Time.Now < _nextClatter ) return;
		if ( MathF.Abs( collision.Contact.NormalSpeed ) <= 100f ) return;
		_nextClatter = Time.Now + 0.15f;
		int idx = Game.Random.Int( 1, 3 );
		string res = $"mount://gmod/sound/physics/metal/weapon_impact_hard{idx}.wav.vsnd";
		if ( !ZGModContent.TryPlayMountedSound( res, collision.Contact.Point, 0.45f, 1.1f, 700f ) )
		{
			string hl2 = $"mount://hl2/sound/physics/metal/weapon_impact_hard{idx}.wav.vsnd";
			if ( !ZGModContent.TryPlayMountedSound( hl2, collision.Contact.Point, 0.45f, 1.1f, 700f ) )
				ZMath.PlaySound3D( ZSounds.ImpactMetal, collision.Contact.Point, 0.25f, 1.1f );
		}
	}
}
