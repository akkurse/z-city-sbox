using Sandbox.Navigation;

namespace ZCity;

public enum ZBotSoundKind
{
	Gunshot,
	SuppressedShot,
	Explosion,
	DoorBreach,
	Scream,
	BombBeep,
	MeleeImpact
}

public sealed partial class ZBotController
{
	private enum ZBotArchetype
	{
		Cautious,
		Tactical,
		Aggressive,
		Nervous
	}

	private enum ZBotSkillTier
	{
		Novice,
		Regular,
		Veteran
	}

	private struct ZBotSoundEvent
	{
		public int Seq;
		public Scene Scene;
		public Vector3 Pos;
		public float RadiusSq;
		public ZBotSoundKind Kind;
		public ZPlayer Source;
		public float Time;
	}

	private const int SoundRingSize = 32;
	private static readonly ZBotSoundEvent[] _soundRing = new ZBotSoundEvent[SoundRingSize];
	private static int _soundWriteIdx;
	private static int _soundSeq;

	private static readonly string[] ChatGunshotRu = [ "кто стреляет", "стрельба где то", "ого стреляют", "что там бахнуло", "тихо стреляют" ];
	private static readonly string[] ChatGunshotEn = [ "who's shooting", "shots?", "hear that?", "gunshots" ];
	private static readonly string[] ChatCorpseRu = [ "тут труп", "кто его", "жесть тут тело", "минус один" ];
	private static readonly string[] ChatCorpseEn = [ "body here", "found a body", "who got him", "dead here" ];
	private static readonly string[] ChatTraitorBluffRu = [ "не я", "кто это был", "я только пришел", "хз кто" ];
	private static readonly string[] ChatTraitorBluffEn = [ "not me", "who was that", "just got here", "idk who" ];
	private static readonly string[] ChatHealNeedRu = [ "есть бинт?", "я ранен", "блин кровь идет", "нужна аптечка" ];
	private static readonly string[] ChatHealNeedEn = [ "any bandages?", "i'm bleeding", "need a medkit" ];
	private static readonly string[] ChatBombPlantedRu = [ "бомба на точке", "заложили", "ставим, прикройте" ];
	private static readonly string[] ChatBombPlantedEn = [ "bomb planted", "it's down", "cover the bomb" ];
	private static readonly string[] ChatBombDefuseRu = [ "иду дефузить", "прикройте", "разминирую" ];
	private static readonly string[] ChatBombDefuseEn = [ "defusing", "cover me", "on the bomb" ];
	private static readonly string[] ChatDeadRu = [ "ну ладно", "найс", "не повезло", "ого", "бывает", "эх" ];
	private static readonly string[] ChatDeadEn = [ "rip", "oof", "unlucky", "nice shot", "welp" ];
	private static readonly string[] ChatRoundEndRu = [ "гг", "норм раунд", "найс", "круто", "весело", "gg" ];
	private static readonly string[] ChatRoundEndEn = [ "gg", "wp", "good round", "nice", "close one" ];

	private static readonly List<ZBotController> _all = new();
	private static Scene _registryScene;
	private static readonly List<ZSpawnPoint> _cachedSpawns = new();
	private static readonly List<ZSpawnPoint> _cachedBombSites = new();
	private static readonly List<ZDoor> _cachedDoors = new();
	private static Scene _mapCacheScene;
	private static int _mapCacheRev = -1;

	public static void ReportSoundEvent( Scene scene, Vector3 pos, float radius, ZBotSoundKind kind, ZPlayer source )
	{
		if ( !Networking.IsHost || !scene.IsValid() || radius <= 10f ) return;
		_soundSeq++;
		_soundRing[_soundWriteIdx] = new ZBotSoundEvent
		{
			Seq = _soundSeq,
			Scene = scene,
			Pos = pos,
			RadiusSq = radius * radius,
			Kind = kind,
			Source = source,
			Time = Time.Now
		};
		_soundWriteIdx = (_soundWriteIdx + 1) % SoundRingSize;
	}

	public static void NotifyPlayerDied( ZGameManager gm, ZPlayer victim, ZPlayer attacker, string cause )
	{
		if ( !Networking.IsHost || !victim.IsValid() ) return;
		var scene = victim.Scene;
		var pos = GetPlayerCenter( victim );
		ReportSoundEvent( scene, pos, 650f, ZBotSoundKind.Scream, attacker );

		// Alert nearby bots who likely witnessed the kill
		if ( scene.IsValid() && attacker.IsValid() && attacker != victim )
		{
			var bots = GetAllInScene( scene );
			for ( int i = 0; i < bots.Count; i++ )
			{
				var b = bots[i];
				if ( !b.IsValid() ) continue;
				var bp = b.Player;
				if ( !bp.IsValid() || bp == victim || bp == attacker || !bp.Organism.IsValid() || !bp.Organism.Alive ) continue;
				if ( bp.WorldPosition.DistanceSquared( pos ) > 520f * 520f ) continue;
				b._alertUntil = MathF.Max( b._alertUntil, Time.Now + 14f );
				var mode = gm?.ModeId ?? ZGameModeId.Homicide;
				if ( mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear && bp.Role is not (ZRole.Traitor or ZRole.Stalker) )
				{
					bool lawfulKill = attacker.Team == ZTeam.Police
						|| victim.Role is ZRole.Traitor or ZRole.Stalker
						|| (victim.PlayerData.IsValid() && victim.PlayerData.Guilt > 5f);
					bool criminalKill = !lawfulKill && (attacker.Role is ZRole.Traitor or ZRole.Stalker
						|| !victim.PlayerData.IsValid()
						|| victim.PlayerData.Guilt <= 5f);
					if ( criminalKill && b.HasLineOfSight( bp, bp.GetEyeTransform().Position, pos + Vector3.Up * 24f, bp.WorldPosition.Distance( pos ) ) )
					{
						b._provokedBy = attacker;
						b._provokedUntil = Time.Now + 20f;
						b._lastKnownEnemyPos = GetPlayerCenter( attacker );
						b._lastEnemySeenAt = Time.Now;
					}
				}
			}
		}

		// Occasional casual dead-chat reaction from slain bot
		if ( gm.IsValid() && victim.IsBot && victim.PlayerData.IsValid() && !IsChatDisabled() && Game.Random.Float() < 0.15f )
		{
			string[] pool = IsEnglishChat() ? ChatDeadEn : ChatDeadRu;
			string msg = Game.Random.FromArray( pool );
			_ = DelayedDeadChatAsync( gm, victim.PlayerData, Game.Random.Float( 1.2f, 2.8f ), msg );
		}
	}

	public static void OnRoundEnded( ZGameManager gm, ZTeam winnerTeam )
	{
		if ( !Networking.IsHost || !gm.IsValid() || IsChatDisabled() ) return;
		var bots = new List<ZPlayerData>();
		var all = ZPlayerData.All();
		for ( int i = 0; i < all.Count; i++ )
		{
			var d = all[i];
			if ( d.IsValid() && d.IsBot && !d.IsSpectator ) bots.Add( d );
		}
		if ( bots.Count == 0 ) return;

		int speakCount = bots.Count >= 3 && Game.Random.Float() < 0.45f ? 2 : 1;
		string[] pool = IsEnglishChat() ? ChatRoundEndEn : ChatRoundEndRu;
		for ( int s = 0; s < speakCount && bots.Count > 0; s++ )
		{
			int idx = Game.Random.Int( 0, bots.Count - 1 );
			var pd = bots[idx];
			bots.RemoveAt( idx );
			string line = Game.Random.FromArray( pool );
			float delay = Game.Random.Float( 1.0f, 3.2f ) + s * Game.Random.Float( 0.6f, 1.4f );
			_ = DelayedRoundEndChatAsync( gm, pd, delay, line );
		}
	}

	private static async Task DelayedDeadChatAsync( ZGameManager gm, ZPlayerData pd, float delay, string text )
	{
		if ( !gm.IsValid() ) return;
		await GameTask.DelaySeconds( delay );
		if ( !Networking.IsHost || !gm.IsValid() || !pd.IsValid() ) return;
		gm.EmitBotChat( pd, text, forceDead: true );
	}

	private static async Task DelayedRoundEndChatAsync( ZGameManager gm, ZPlayerData pd, float delay, string text )
	{
		if ( !gm.IsValid() ) return;
		await GameTask.DelaySeconds( delay );
		if ( !Networking.IsHost || !gm.IsValid() || !pd.IsValid() ) return;
		gm.EmitBotChat( pd, text, isRoundEnd: true );
	}

	private static bool IsChatDisabled() => string.Equals( (ZConVars.BotChat ?? "ru").Trim(), "off", StringComparison.OrdinalIgnoreCase );
	private static bool IsEnglishChat() => string.Equals( (ZConVars.BotChat ?? "ru").Trim(), "en", StringComparison.OrdinalIgnoreCase );

	public static IReadOnlyList<ZBotController> All => GetAllInScene( Game.ActiveScene );

	public static IReadOnlyList<ZBotController> GetAllInScene( Scene scene )
	{
		EnsureRegistryScene( scene );
		for ( int i = _all.Count - 1; i >= 0; i-- )
		{
			var b = _all[i];
			if ( !b.IsValid() || !b.Active || b.Scene != scene )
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
		foreach ( var b in scene.GetAllComponents<ZBotController>() )
		{
			if ( b.IsValid() && b.Active )
				_all.Add( b );
		}
	}

	private static void EnsureMapCaches( Scene scene )
	{
		if ( !scene.IsValid() ) return;
		int rev = ZMapLoader.MapLoadRevision;
		if ( _mapCacheScene == scene && _mapCacheRev == rev ) return;
		_mapCacheScene = scene;
		_mapCacheRev = rev;
		_cachedSpawns.Clear();
		_cachedBombSites.Clear();
		foreach ( var s in scene.GetAllComponents<ZSpawnPoint>() )
		{
			if ( !s.IsValid() || !s.Active ) continue;
			_cachedSpawns.Add( s );
			if ( s.Kind is ZSpawnKind.BombSiteA or ZSpawnKind.BombSiteB )
				_cachedBombSites.Add( s );
		}
		_cachedDoors.Clear();
		foreach ( var d in scene.GetAllComponents<ZDoor>() )
			if ( d.IsValid() ) _cachedDoors.Add( d );
	}

	private static void Server_ToggleSandboxCombat()
	{
		SandboxCombat = !SandboxCombat;
		Log.Info( $"[Z-City] Sandbox bot combat: {(SandboxCombat ? "ON" : "OFF")}" );
	}

	// Navigation & stuck detection
	private Vector3 _moveTarget;
	private Vector3 _pathComputedTarget;
	private readonly List<Vector3> _pathPoints = new();
	private int _pathIndex;
	private float _nextRepath;
	private Vector3 _smoothedMoveDir;
	private Vector3 _stuckCheckPos;
	private float _nextStuckCheck;
	private int _stuckTicks;
	private float _avoidDir;
	private float _avoidUntil;
	private float _nextDoorInteract;
	private float _nextJumpTry;
	private float _nextWander;
	private bool _inZoneEscape;

	// Think, combat & aiming
	private float _nextThink;
	private float _nextFireBurst;
	private float _burstFireUntil;
	private float _nextFakeUpTry;
	private bool _wasFaked;
	private int _failedFakeUpCount;
	private float _ragdollWiggleUntil;
	private Vector3 _ragdollWiggleDir;
	private float _nextHealTry;
	private float _healHoldUntil;
	private float _healApplyAt;
	private ZWeaponItem _pendingMedItem;
	private int _pendingMedMode;
	private ZDislocationPart? _pendingDislocation;
	private int _preHealWeaponIdx = -1;
	private float _meleeBlockUntil;
	private float _nextMeleeBlockTry;
	private float _tacticalCrouchUntil;
	private float _combatReactionUntil;
	private ZPlayer _enemy;
	private ZPlayer _lastCombatEnemy;
	private bool _holdingAngle;
	private bool _combatClosing;
	private float _combatPostureLockUntil;
	private bool _meleeClosing;
	private float _nextWeaponSwitchAt;
	private float _holdFirePauseUntil;
	private Vector3 _spawnPos;
	private bool _hasSpottedEnemy;
	private Vector3 _openingSpawnTarget;
	private bool _hasOpeningSpawnTarget;
	private bool _openingSpawnReached;
	private Vector3 _lastKnownEnemyPos;
	private float _lastEnemySeenAt;
	private ZPlayer _provokedBy;
	private float _provokedUntil;
	private float _lastObservedHitTime = -100f;
	private ZWorldPickup _lootTarget;
	private ZWorldPickup _ignoredLoot;
	private float _ignoredLootUntil;
	private float _strafeDir = 1f;
	private float _nextStrafeFlip;

	// Personality, skill, hearing, human motorics & gamemode objectives
	private ZBotArchetype _archetype = ZBotArchetype.Tactical;
	private ZBotSkillTier _skillTier = ZBotSkillTier.Regular;
	private float _tierSkill = 1.0f;
	private int _lastSeenSoundSeq;
	private Vector3 _investigatePos;
	private float _investigateUntil;
	private bool _investigateNear;
	private float _alertUntil;
	private float _idleUntil;
	private float _nextIdlePauseAt;
	private float _idleLookYawOffset;
	private float _idleLookPitchOffset;
	private float _nextIdleLookShift;
	private float _ambientLookX;
	private float _ambientLookY;
	private Vector3 _glancePos;
	private float _glanceUntil;
	private float _nextSocialGazeAt;
	private float _nextCorpseScanAt;
	private readonly HashSet<Guid> _seenCorpseIds = new();
	private float _nextFlashlightCheckAt;
	private float _tacticalLean;
	private float _tacticalLeanUntil;
	private float _fleeUntil;
	private Vector3 _fleeTarget;
	private float _lastCombatSweepAt;
	private Angles _acqError;
	private ZPlayer _ambushTarget;
	private Vector3 _chosenBombSite;
	private bool _hasChosenBombSite;
	private bool _announcedBombAction;
	private string _pendingChatText;
	private float _pendingChatAt;
	private bool _pendingChatRadio;
	private bool _pendingChatWhisper;

	// Smooth render-rate look angles (prevents per-shot snap & fixed-tick jitter in ZValveBipedRetarget)
	private Angles _baseEyeAngles;
	private Angles _desiredEyeAngles;
	private bool _hasDesiredEyeAngles;
	private Angles _aimOffset;
	private Angles _aimOffsetTarget;
	private float _nextAimDrift;

	// Visceral melee/gunshot hit-reaction, stagger, knockback & ragdoll knockdown state
	private float _hitStaggerUntil;
	private Angles _hitFlinchAng;
	private float _hitFlinchLean;
	private float _hitLookX;
	private float _hitLookY;
	private float _flinchFlip = 1f;
	private int _recentMeleeHits;
	private float _recentMeleeWindowUntil;
	private int _prevBruises;
	private int _prevSlashWounds;
	private int _prevStabWounds;
	private float _prevSkull;
	private float _prevJaw;
	private float _prevBrain;
	private float _prevPainTotal;

	// Staggered trace & scan caches (reduces per-bot 60Hz raycasts & scene loops to ~7-10 Hz staggered by bot ID)
	private ZPlayer _cachedPlayer;
	private float _staggerPhase;
	private float _nextCombatTraceAt;
	private ZPlayer _cachedLosEnemy;
	private bool _cachedAimLos;
	private bool _cachedAimHead;
	private bool _cachedWallBehind;
	private bool _cachedMuzzleBlocked;
	private bool _cachedFriendlyInWay;
	private bool _cachedLauncherUnsafe;
	private float _nextSepAt;
	private Vector3 _cachedSepVec;
	private float _nextAvoidAt;
	private Vector3 _lastAvoidInDir;
	private Vector3 _cachedAvoidOutDir;
	private float _nextCeilingCheckAt;
	private bool _cachedLowCeiling;

	public ZPlayer Player => _cachedPlayer.IsValid() ? _cachedPlayer : (_cachedPlayer = GetComponent<ZPlayer>());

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

	protected override void OnDestroy()
	{
		if ( Networking.IsHost )
		{
			var ply = _cachedPlayer;
			if ( ply.IsValid() ) ZBombEntity.ReleaseBotCarrier( ply );
		}
		_all.Remove( this );
		_seenCorpseIds.Clear();
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		_staggerPhase = ((uint)GameObject.Id.GetHashCode() % 16) * (0.14f / 16f);
		_nextCombatTraceAt = Time.Now + _staggerPhase;
		_nextSepAt = Time.Now + _staggerPhase * 0.7f;
		_nextAvoidAt = Time.Now + _staggerPhase * 0.8f;
		_nextCeilingCheckAt = Time.Now + _staggerPhase;
		_nextCorpseScanAt = Time.Now + 0.6f + _staggerPhase * 5f;
		_nextSocialGazeAt = Time.Now + 0.4f + _staggerPhase * 4f;
		_nextFlashlightCheckAt = Time.Now + 0.5f + _staggerPhase * 3f;
		_nextIdlePauseAt = Time.Now + Game.Random.Float( 10f, 22f );
		_lastSeenSoundSeq = _soundSeq;
		var ply = Player;
		if ( ply.IsValid() )
		{
			int botId = ply.PlayerData.IsValid() ? ply.PlayerData.BotId : Math.Abs( GameObject.Id.GetHashCode() );
			_archetype = (ZBotArchetype)(Math.Abs( botId * 17 + 3 ) % 4);
			int tierRoll = Math.Abs( botId * 31 + 7 ) % 100;
			if ( tierRoll < 25 ) { _skillTier = ZBotSkillTier.Novice; _tierSkill = 0.72f; }
			else if ( tierRoll < 75 ) { _skillTier = ZBotSkillTier.Regular; _tierSkill = 1.0f; }
			else { _skillTier = ZBotSkillTier.Veteran; _tierSkill = 1.28f; }

			_baseEyeAngles = SanitizeAngles( ply.SyncedEyeAngles );
			_desiredEyeAngles = _baseEyeAngles;
			_hasDesiredEyeAngles = true;
			_stuckCheckPos = ply.WorldPosition;
			_spawnPos = ply.WorldPosition;
			_hasSpottedEnemy = false;
			_hasOpeningSpawnTarget = false;
			_openingSpawnReached = false;
			if ( ply.Organism.IsValid() )
			{
				_lastObservedHitTime = ply.Organism.LastHitTime;
				SnapshotOrganismHits( ply.Organism );
			}
		}
		_strafeDir = Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f;
		_flinchFlip = _strafeDir;
		_nextThink = Time.Now + Game.Random.Float( 0.05f, 0.25f );
		_nextStuckCheck = Time.Now + 1.0f;
	}

	private float GetEffectiveSkill() => Math.Clamp( _tierSkill * Math.Clamp( ZConVars.BotSkill, 0.3f, 1.5f ), 0.35f, 1.65f );

	private float RollReactionDelay()
	{
		float globalScale = Math.Clamp( ZConVars.BotSkill, 0.5f, 1.4f );
		float baseDelay = _skillTier switch
		{
			ZBotSkillTier.Novice => Game.Random.Float( 0.45f, 0.72f ),
			ZBotSkillTier.Veteran => Game.Random.Float( 0.18f, 0.34f ),
			_ => Game.Random.Float( 0.28f, 0.50f )
		};
		return baseDelay / globalScale;
	}

	private void BeginAimAcquisition( float extraSpread = 1f )
	{
		float effSkill = GetEffectiveSkill();
		float mag = Math.Clamp( Game.Random.Float( 1.6f, 4.8f ) * extraSpread / effSkill, 0.8f, 6.2f );
		float sY = Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f;
		float sP = Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f;
		_acqError = new Angles( sP * mag * 0.55f, sY * mag, 0f );
	}

	private void QueueBotChat( string[] ruPool, string[] enPool, float chance, bool preferRadio = false, bool whisper = false )
	{
		if ( IsChatDisabled() || !string.IsNullOrEmpty( _pendingChatText ) ) return;
		if ( Game.Random.Float() >= chance ) return;
		var pool = IsEnglishChat() ? enPool : ruPool;
		if ( pool is not { Length: > 0 } ) return;
		_pendingChatText = Game.Random.FromArray( pool );
		_pendingChatAt = Time.Now + Game.Random.Float( 1.4f, 3.6f );
		_pendingChatRadio = preferRadio;
		_pendingChatWhisper = whisper;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) return;
		if ( ply.Organism.Otrub || (ply.Fake.IsValid() && ply.Fake.IsFaked) ) return;
		if ( ZGameManager.Current?.IsPlayersFrozen == true || ply.IsFrozen ) return;

		if ( !_hasDesiredEyeAngles )
		{
			_baseEyeAngles = SanitizeAngles( ply.SyncedEyeAngles );
			_desiredEyeAngles = _baseEyeAngles;
			_hasDesiredEyeAngles = true;
		}

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );
		bool staggered = Time.Now < _hitStaggerUntil;
		float skillTurn = 0.88f + GetEffectiveSkill() * 0.22f;
		float turnRate = staggered ? 3.0f : (State is ZBotState.Combat or ZBotState.Chase ? 11.5f * skillTurn : State == ZBotState.Idle ? 3.4f : 5.8f);
		var targetAng = _desiredEyeAngles;
		if ( State == ZBotState.Idle && !_enemy.IsValid() )
			targetAng = SanitizeAngles( new Angles( targetAng.pitch + _idleLookPitchOffset, targetAng.yaw + _idleLookYawOffset, 0f ) );
		var curRot = _baseEyeAngles.ToRotation();
		var dstRot = targetAng.ToRotation();
		_baseEyeAngles = SanitizeAngles( Rotation.Slerp( curRot, dstRot, Math.Clamp( dt * turnRate, 0f, 1f ) ).Angles() );

		// Smoothly recover directional hit-flinch aim snap, tactical corner lean, and head glance
		_hitFlinchAng = Angles.Lerp( _hitFlinchAng, Angles.Zero, Math.Clamp( dt * 7.5f, 0f, 1f ) );
		if ( MathF.Abs( _hitFlinchAng.pitch ) < 0.15f && MathF.Abs( _hitFlinchAng.yaw ) < 0.15f )
			_hitFlinchAng = Angles.Zero;

		_hitFlinchLean = MathX.Lerp( _hitFlinchLean, 0f, Math.Clamp( dt * 5.5f, 0f, 1f ) );
		if ( MathF.Abs( _hitFlinchLean ) < 0.02f ) _hitFlinchLean = 0f;
		float desiredLean = MathF.Abs( _hitFlinchLean ) > 0.05f ? _hitFlinchLean : _tacticalLean;
		float leanRate = MathF.Abs( _hitFlinchLean ) > 0.05f ? 14f : 5.2f;
		float nextLean = MathX.Lerp( ply.LeanAmount, desiredLean, Math.Clamp( dt * leanRate, 0f, 1f ) );
		if ( MathF.Abs( nextLean ) < 0.015f && MathF.Abs( desiredLean ) < 0.015f ) nextLean = 0f;
		if ( MathF.Abs( ply.LeanAmount - nextLean ) > 0.01f )
			ply.LeanAmount = nextLean;

		_hitLookX = MathX.Lerp( _hitLookX, 0f, Math.Clamp( dt * 6.5f, 0f, 1f ) );
		_hitLookY = MathX.Lerp( _hitLookY, 0f, Math.Clamp( dt * 6.5f, 0f, 1f ) );
		if ( MathF.Abs( _hitLookX ) < 0.2f ) _hitLookX = 0f;
		if ( MathF.Abs( _hitLookY ) < 0.2f ) _hitLookY = 0f;
		float targetLookX = Math.Clamp( _hitLookX + _ambientLookX, -55f, 55f );
		float targetLookY = Math.Clamp( _hitLookY + _ambientLookY, -45f, 45f );
		if ( MathF.Abs( ply.SyncedLookX - targetLookX ) > 0.25f )
			ply.SyncedLookX = targetLookX;
		if ( MathF.Abs( ply.SyncedLookY - targetLookY ) > 0.25f )
			ply.SyncedLookY = targetLookY;

		var nextAng = SanitizeAngles( _baseEyeAngles + _hitFlinchAng );
		var curSyncAng = ply.SyncedEyeAngles;
		if ( MathF.Abs( nextAng.pitch - curSyncAng.pitch ) > 0.15f
			|| MathF.Abs( nextAng.yaw - curSyncAng.yaw ) > 0.15f
			|| MathF.Abs( nextAng.roll - curSyncAng.roll ) > 0.15f )
		{
			ply.SyncedEyeAngles = nextAng;
		}
		if ( ply.Controller.IsValid() )
			ply.Controller.EyeAngles = nextAng;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Scene.IsValid() ) return;
		var ply = Player;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) return;

		if ( !_hasDesiredEyeAngles )
		{
			_baseEyeAngles = SanitizeAngles( ply.SyncedEyeAngles );
			_desiredEyeAngles = _baseEyeAngles;
			_hasDesiredEyeAngles = true;
		}

		if ( ZGameManager.Current?.IsPlayersFrozen == true || ply.IsFrozen )
		{
			ClearBotInputs( ply );
			return;
		}

		// Try standing back up if knocked into conscious ragdoll (roll if on fire or wiggle clear if stand-up is blocked)
		if ( ply.Fake.IsValid() && ply.Fake.IsFaked )
		{
			_wasFaked = true;
			CancelPendingHeal();
			ClearBotInputs( ply );
			if ( ply.Organism.LastHitTime > _lastObservedHitTime )
			{
				_lastObservedHitTime = ply.Organism.LastHitTime;
				SnapshotOrganismHits( ply.Organism );
			}
			if ( ply.Organism.IsOnFire && !ply.Organism.Otrub )
				ply.NetInputMove = new Vector3( 0f, _strafeDir, 0f );
			else if ( !ply.Organism.Otrub && Time.Now < _ragdollWiggleUntil )
				ply.NetInputMove = _ragdollWiggleDir;

			if ( !ply.Organism.Otrub && !ply.Organism.IsLightStunned && ply.Organism.StunUntil <= Time.Now && Time.Now >= _nextFakeUpTry )
			{
				bool restrained = ply.Fake.HasNails || ply.Fake.HasDuctTape;
				if ( restrained )
				{
					// Pace nail/duct-tape struggles so bots don't self-bleed to death in 4 seconds
					_nextFakeUpTry = Time.Now + Game.Random.Float( 2.2f, 3.0f );
					ply.Fake.TryExitFake( false );
				}
				else if ( ply.Organism.CanFakeUp( out _ ) )
				{
					bool exited = ply.Fake.TryExitFake( false );
					if ( !exited && ply.Fake.IsFaked )
					{
						_failedFakeUpCount++;
						_nextFakeUpTry = Time.Now + 1.25f;
						// Inject brief A/D roll + W/S wiggle to slide out from under tables, crates, or low ledges
						_strafeDir = -_strafeDir;
						float fwdWiggle = (_failedFakeUpCount % 2 == 0) ? 1f : -0.8f;
						_ragdollWiggleDir = new Vector3( fwdWiggle, _strafeDir, 0f );
						_ragdollWiggleUntil = Time.Now + 0.85f;
						ply.NetInputMove = _ragdollWiggleDir;
					}
					else if ( exited )
					{
						_failedFakeUpCount = 0;
						_ragdollWiggleUntil = 0f;
					}
				}
				else
				{
					_nextFakeUpTry = Time.Now + 1.5f;
				}
			}
			return;
		}

		// Re-sync eye angles & stuck anchor cleanly on the first tick after exiting fake ragdoll (zero yaw snap!)
		if ( _wasFaked )
		{
			_wasFaked = false;
			_failedFakeUpCount = 0;
			_ragdollWiggleUntil = 0f;
			_baseEyeAngles = SanitizeAngles( ply.SyncedEyeAngles );
			_desiredEyeAngles = _baseEyeAngles;
			_hasDesiredEyeAngles = true;
			_stuckCheckPos = ply.WorldPosition;
			_stuckTicks = 0;
		}

		if ( ply.Organism.Otrub || !ply.Organism.CanMove )
		{
			CancelPendingHeal();
			ClearBotInputs( ply );
			return;
		}

		// Track damage hit-reactions (stagger, flinch, knockback, heavy melee knockdown) & provocation immediately
		CheckProvocation( ply );
		if ( ply.Fake.IsValid() && ply.Fake.IsFaked )
		{
			_wasFaked = true;
			CancelPendingHeal();
			ClearBotInputs( ply );
			return;
		}

		if ( Time.Now >= _nextThink )
		{
			_nextThink = Time.Now + Game.Random.Float( 0.20f, 0.34f );
			Think( ply );
		}

		// Flush delayed human-like chat message when typing window finishes
		if ( !string.IsNullOrEmpty( _pendingChatText ) && Time.Now >= _pendingChatAt )
		{
			bool busyShooting = Time.Now < _burstFireUntil;
			if ( !busyShooting && ply.PlayerData.IsValid() )
			{
				string txt = _pendingChatText;
				bool radio = _pendingChatRadio;
				bool whisper = _pendingChatWhisper;
				_pendingChatText = null;
				ZGameManager.Current?.EmitBotChat( ply.PlayerData, txt, whisper: whisper, preferRadio: radio );
			}
			else if ( busyShooting )
			{
				_pendingChatAt = Time.Now + 0.5f;
			}
		}

		ExecuteSteeringAndCombat( ply );
	}

	private void ClearBotInputs( ZPlayer ply )
	{
		if ( ply.Controller.IsValid() )
			ply.Controller.WishVelocity = Vector3.Zero;
		if ( ply.NetInputMove != Vector3.Zero ) ply.NetInputMove = Vector3.Zero;
		if ( ply.NetInputAttack1 ) ply.NetInputAttack1 = false;
		if ( ply.NetInputAttack2 ) ply.NetInputAttack2 = false;
		if ( ply.NetInputRun ) ply.NetInputRun = false;
		if ( ply.NetInputWalk ) ply.NetInputWalk = false;
		if ( ply.NetInputUse ) ply.NetInputUse = false;
		if ( ply.IsAiming ) ply.IsAiming = false;
		if ( ply.LeanAmount != 0f ) ply.LeanAmount = 0f;
		if ( ply.SyncedLookX != 0f ) ply.SyncedLookX = 0f;
		if ( ply.SyncedLookY != 0f ) ply.SyncedLookY = 0f;
		_hitFlinchAng = Angles.Zero;
		_hitFlinchLean = 0f;
		_tacticalLean = 0f;
		_ambientLookX = 0f;
		_ambientLookY = 0f;
		_hitLookX = 0f;
		_hitLookY = 0f;
		_burstFireUntil = 0f;
		_meleeBlockUntil = 0f;
		_smoothedMoveDir = Vector3.Zero;
	}

	private void CancelPendingHeal()
	{
		_pendingMedItem = null;
		_pendingDislocation = null;
		_healApplyAt = 0f;
		_healHoldUntil = 0f;
	}

	private void SnapshotOrganismHits( ZOrganism org )
	{
		_prevBruises = org.Bruises;
		_prevSlashWounds = org.SlashWounds;
		_prevStabWounds = org.StabWounds;
		_prevSkull = org.Skull;
		_prevJaw = org.Jaw;
		_prevBrain = org.Brain;
		_prevPainTotal = org.Pain + org.PainAdd;
	}

	private void CheckProvocation( ZPlayer ply )
	{
		var org = ply.Organism;
		if ( org.LastHitTime > _lastObservedHitTime )
		{
			_lastObservedHitTime = org.LastHitTime;
			var attacker = org.LastAttacker?.GetComponentInParent<ZPlayer>();

			// Classify impact for visceral hit-reaction (works even when BotsPacified is on!)
			bool gotBruise = org.Bruises > _prevBruises;
			bool gotSlash = org.SlashWounds > _prevSlashWounds || org.StabWounds > _prevStabWounds;
			bool gotStab = org.StabWounds > _prevStabWounds;
			bool gotHeadTrauma = org.Skull > _prevSkull + 0.005f || org.Jaw > _prevJaw + 0.005f || org.Brain > _prevBrain + 0.005f;
			float painJump = MathF.Max( 0f, (org.Pain + org.PainAdd) - _prevPainTotal );
			float estDmg = org.LastHitForce.Length / 18f;
			SnapshotOrganismHits( org );

			var hitDef = !string.IsNullOrEmpty( org.LastAttackerWeapon ) ? ZWeaponDatabase.Get( org.LastAttackerWeapon ) : null;
			bool isMeleeWeapon = hitDef is { Category: ZWeaponCategory.Melee or ZWeaponCategory.Hands }
				|| string.Equals( org.LastAttackerWeapon, "weapon_hands_sh", StringComparison.OrdinalIgnoreCase );
			bool closeNonGun = attacker.IsValid() && attacker != ply && attacker.WorldPosition.Distance( ply.WorldPosition ) < 115f && hitDef?.IsFirearm != true;
			bool isMeleeHit = gotBruise || gotSlash || isMeleeWeapon || closeNonGun;
			bool isBluntHit = isMeleeHit && (gotBruise || hitDef is null || hitDef.Category == ZWeaponCategory.Hands || hitDef.IsBlunt);
			bool isHeavyBluntWeapon = hitDef?.Id is "weapon_hg_sledgehammer" or "weapon_bat" or "weapon_hg_axe"
				or "weapon_hg_crowbar" or "weapon_hg_crowbar_gordon" or "weapon_hg_shovel" or "weapon_ram"
				or "weapon_pan" or "weapon_leadpipe" or "weapon_gymnasticstick" or "weapon_chair_leg" or "weapon_table_leg"
				or "weapon_hg_tonfa" or "weapon_hg_extinguisher" or "weapon_hg_stunstick"
				or "weapon_hatchet" or "weapon_tomahawk" or "weapon_hammer";

			var eyeRot = ply.SyncedEyeAngles.ToRotation();
			var hitDir = org.LastHitForce.LengthSquared > 1f
				? org.LastHitForce.Normal
				: (attacker.IsValid() && attacker != ply ? (ply.WorldPosition - attacker.WorldPosition).Normal : -eyeRot.Forward);
			var hitFlat = hitDir.WithZ( 0f );
			if ( hitFlat.LengthSquared > 0.001f ) hitFlat = hitFlat.Normal;
			else hitFlat = -eyeRot.Forward.WithZ( 0f ).Normal;

			float fwdDot = Vector3.Dot( hitFlat, eyeRot.Forward );
			float sideDot = Vector3.Dot( hitFlat, eyeRot.Right );
			float sideSign = MathF.Abs( sideDot ) > 0.22f ? MathF.Sign( sideDot ) : (_flinchFlip = -_flinchFlip);

			// 1. Directional aim flinch, 3P spine lean buckle & head whip (instant frame-0 reaction!)
			float flinchScale = isMeleeHit
				? (gotHeadTrauma || isHeavyBluntWeapon || gotStab ? 1.35f : 1.0f)
				: 0.45f;
			float pitchKick = (fwdDot < 0.1f ? -22f : 18f) * flinchScale;
			float yawKick = sideSign * Game.Random.Float( 16f, 26f ) * flinchScale;
			_hitFlinchAng = new Angles(
				Math.Clamp( _hitFlinchAng.pitch + pitchKick, -42f, 36f ),
				Math.Clamp( _hitFlinchAng.yaw + yawKick, -45f, 45f ),
				0f );
			_hitFlinchLean = Math.Clamp( sideSign * (isMeleeHit ? 1.15f : 0.55f) * Math.Clamp( flinchScale, 0.7f, 1.15f ), -1.3f, 1.3f );
			_hitLookX = Math.Clamp( -sideSign * 42f * flinchScale, -55f, 55f );
			_hitLookY = Math.Clamp( (fwdDot < 0.1f ? -32f : 26f) * flinchScale, -45f, 45f );

			ply.LeanAmount = _hitFlinchLean;
			ply.SyncedLookX = _hitLookX;
			ply.SyncedLookY = _hitLookY;
			var snapAng = SanitizeAngles( _baseEyeAngles + _hitFlinchAng );
			ply.SyncedEyeAngles = snapAng;
			if ( ply.Controller.IsValid() )
				ply.Controller.EyeAngles = snapAng;

			// 2. Hit-stagger window pausing WishVelocity so melee knockback visibly shoves the bot back
			if ( isMeleeHit )
			{
				bool heavyHit = gotHeadTrauma || isHeavyBluntWeapon || gotStab;
				float staggerDur = heavyHit ? 0.42f : 0.28f;
				_hitStaggerUntil = MathF.Max( _hitStaggerUntil, Time.Now + staggerDur );
				_burstFireUntil = 0f;
				_nextFireBurst = MathF.Max( _nextFireBurst, Time.Now + staggerDur + 0.08f );
				_smoothedMoveDir = Vector3.Zero;
				ply.NetInputAttack1 = false;
				ply.NetInputAttack2 = false;
				ply.NetInputRun = false;
				ply.NetInputMove = Vector3.Zero;
				if ( ply.Controller.IsValid() )
				{
					ply.Controller.WishVelocity = Vector3.Zero;
					if ( ply.Controller.Body.IsValid() && hitFlat.LengthSquared > 0.01f )
					{
						// Guarantee crisp minimum knockback velocity without double-stacking stronger impulses from Combat.cs
						float curAlong = Vector3.Dot( ply.Controller.Body.Velocity.WithZ( 0f ), hitFlat );
						float minKb = heavyHit ? 185f : 135f;
						if ( curAlong < minKb )
							ply.Controller.Body.Velocity += hitFlat * (minKb - curAlong) + (ply.Controller.IsOnGround ? Vector3.Up * (heavyHit ? 34f : 22f) : Vector3.Zero);
					}
				}

				if ( Time.Now > _recentMeleeWindowUntil ) _recentMeleeHits = 0;
				_recentMeleeHits++;
				_recentMeleeWindowUntil = Time.Now + 2.4f;

				// 3. Heavy melee headshots, heavy blunt swings & rapid melee combos knock bots cleanly into fake ragdoll
				bool heavyMeleeKnockdown = org.Alive && !org.GodMode && !(ply.Fake?.IsFaked ?? false) && (
					(gotHeadTrauma && (isBluntHit || isHeavyBluntWeapon || estDmg >= 22f || painJump >= 10f))
					|| (isHeavyBluntWeapon && (estDmg >= 26f || painJump >= 16f || _recentMeleeHits >= 2))
					|| (isBluntHit && _recentMeleeHits >= 3)
					|| (org.Pain >= 52f && _recentMeleeHits >= 2)
				);
				if ( heavyMeleeKnockdown )
				{
					if ( ply.Controller?.Body.IsValid() == true && hitFlat.LengthSquared > 0.01f )
					{
						float curKb = Vector3.Dot( ply.Controller.Body.Velocity.WithZ( 0f ), hitFlat );
						if ( curKb < 210f )
							ply.Controller.Body.Velocity += hitFlat * (210f - curKb) + Vector3.Up * 42f;
					}
					float stunDur = gotHeadTrauma || isHeavyBluntWeapon ? 2.0f : 1.5f;
					org.LightStunPlayer( stunDur );
					_nextFakeUpTry = Time.Now + stunDur + 0.35f;
					_recentMeleeHits = 0;
				}
			}
			else
			{
				_hitStaggerUntil = MathF.Max( _hitStaggerUntil, Time.Now + 0.10f );
			}

			if ( attacker.IsValid() && attacker != ply && attacker.Organism.IsValid() && attacker.Organism.Alive )
			{
				if ( _provokedBy != attacker )
				{
					_combatReactionUntil = MathF.Max( _combatReactionUntil, Time.Now + RollReactionDelay() );
					BeginAimAcquisition( 1.15f );
				}
				_provokedBy = attacker;
				_provokedUntil = Time.Now + 25f;
				_hasSpottedEnemy = true;
				_lastCombatEnemy = attacker;
				_alertUntil = MathF.Max( _alertUntil, Time.Now + 18f );
				_lastKnownEnemyPos = GetPlayerCenter( attacker );
				_lastEnemySeenAt = Time.Now;
				_nextThink = MathF.Min( _nextThink, Time.Now + 0.05f );
			}
		}

		if ( _provokedBy.IsValid() )
		{
			if ( Time.Now >= _provokedUntil || !_provokedBy.Organism.IsValid() || !_provokedBy.Organism.Alive || _provokedBy.Organism.Otrub )
			{
				_provokedBy = null;
				_provokedUntil = 0f;
			}
		}
		else
		{
			_provokedBy = null;
		}
	}

	private void Think( ZPlayer ply )
	{
		var gm = ZGameManager.Current;
		var org = ply.Organism;
		var inv = ply.Inventory;
		var wep = ply.Weapons;
		if ( !inv.IsValid() || !wep.IsValid() ) return;

		var mode = gm?.ModeId ?? ZGameModeId.Homicide;
		_inZoneEscape = false;

		if ( _lastCombatEnemy.IsValid() )
		{
			if ( !_lastCombatEnemy.Organism.IsValid() || !_lastCombatEnemy.Organism.Alive || _lastCombatEnemy.Organism.Otrub || _lastCombatEnemy.Organism.Handcuffed || Time.Now - _lastEnemySeenAt >= 5.5f )
				_lastCombatEnemy = null;
		}
		else
		{
			_lastCombatEnemy = null;
		}

		// 1. Scan for visible enemies first (so bots never magic-heal mid-gunfight!)
		bool attackAllowed = !(gm?.IsAttackLocked ?? false) && !BotsPacified;
		var prevEnemy = _enemy;
		_enemy = attackAllowed ? FindBestEnemy( ply, mode, gm ) : null;
		float enemyDist = _enemy.IsValid() ? ply.WorldPosition.Distance( GetPlayerCenter( _enemy ) ) : float.MaxValue;

		// 2. Continue or finish an active visible self-treatment windup (abort if enemy threatens close!)
		if ( _pendingMedItem is not null || _pendingDislocation.HasValue )
		{
			bool dangerClose = _enemy.IsValid() && enemyDist < 360f;
			if ( dangerClose || org.Handcuffed || (org.LArmAmputated && org.RArmAmputated) )
			{
				CancelPendingHeal();
				RestorePreHealWeapon( inv );
				_nextHealTry = Time.Now + 1.5f;
			}
			else
			{
				State = ZBotState.Heal;
				_moveTarget = ply.WorldPosition;

				if ( _pendingMedItem is not null )
				{
					int medIdx = inv.Items.IndexOf( _pendingMedItem );
					if ( medIdx < 0 )
					{
						CancelPendingHeal();
						RestorePreHealWeapon( inv );
						_nextHealTry = Time.Now + 1.5f;
					}
					else
					{
						_pendingMedItem.MedMode = _pendingMedMode;
						if ( inv.ActiveIndex != medIdx ) inv.SelectIndex( medIdx );
						if ( Time.Now >= _healApplyAt )
						{
							UseBotMedicine( ply, org, inv, wep, _pendingMedItem );
							_pendingMedItem = null;
							_pendingDislocation = null;
							_healApplyAt = 0f;
							_nextHealTry = Time.Now + 2.4f;
							_healHoldUntil = Time.Now + 0.35f;
						}
						return;
					}
				}
				else if ( _pendingDislocation.HasValue )
				{
					if ( Time.Now >= _healApplyAt )
					{
						org.TryFixDislocation( _pendingDislocation.Value, ply, out _ );
						_pendingDislocation = null;
						_healApplyAt = 0f;
						_nextHealTry = Time.Now + 2.4f;
						_healHoldUntil = Time.Now + 0.35f;
					}
					return;
				}
			}
		}

		// Brief post-treatment hold beat before re-drawing weapon (abort immediately if enemy is visible)
		if ( Time.Now < _healHoldUntil && !_enemy.IsValid() )
		{
			State = ZBotState.Heal;
			_moveTarget = ply.WorldPosition;
			return;
		}
		if ( _preHealWeaponIdx >= 0 && Time.Now >= _healHoldUntil )
		{
			RestorePreHealWeapon( inv );
		}

		// 3. Start realistic self-medical triage ONLY when out of immediate enemy LOS (or ducked behind cover)
		bool canStartHeal = !_enemy.IsValid() && Time.Now >= _nextHealTry && !wep.IsReloading && wep.ShootgunReloadUntil <= Time.Now;
		if ( canStartHeal )
		{
			if ( TryBeginSelfMedical( ply, org, inv ) )
			{
				State = ZBotState.Heal;
				_moveTarget = ply.WorldPosition;
				return;
			}
			// Rate-limit failed / unneeded medical checks so moving bots never spam 4x/s
			_nextHealTry = Time.Now + 1.5f;
		}

		// 4. Firearm reload, bolt/pump cycle & safety check
		MaintainActiveFirearm( ply, inv, wep );

		if ( _enemy.IsValid() )
		{
			bool sameRecentEnemy = _lastCombatEnemy == _enemy && Time.Now - _lastEnemySeenAt < 4.5f;
			if ( !sameRecentEnemy )
			{
				_combatReactionUntil = MathF.Max( _combatReactionUntil, Time.Now + RollReactionDelay() );
				BeginAimAcquisition();
			}
			else if ( prevEnemy != _enemy )
			{
				_combatReactionUntil = MathF.Max( _combatReactionUntil, Time.Now + Game.Random.Float( 0.08f, 0.16f ) );
				if ( Time.Now - _lastEnemySeenAt > 0.9f )
					BeginAimAcquisition( 0.45f );
			}
			_hasSpottedEnemy = true;
			_lastCombatEnemy = _enemy;
			_holdingAngle = false;
			_idleUntil = 0f;
			_investigateUntil = 0f;
			_ambushTarget = null;
			_announcedBombAction = false;

			var enemyPos = GetPlayerCenter( _enemy );
			_lastKnownEnemyPos = enemyPos;
			_lastEnemySeenAt = Time.Now;
			float eDist = ply.WorldPosition.Distance( enemyPos );

			bool hasWeapon = SelectBestWeapon( ply, eDist, mode );
			bool shouldFlee = !hasWeapon
				&& ply.Role == ZRole.Innocent
				&& mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear
				&& eDist < 1400f
				&& !(_provokedBy == _enemy && eDist < 95f);

			if ( shouldFlee )
			{
				State = ZBotState.Flee;
				bool keepFleeTarget = Time.Now < _fleeUntil
					&& _fleeTarget != Vector3.Zero
					&& ply.WorldPosition.WithZ( 0f ).Distance( _fleeTarget.WithZ( 0f ) ) > 64f;
				if ( !keepFleeTarget )
				{
					var away = (ply.WorldPosition - enemyPos).WithZ( 0f );
					var awayDir = away.LengthSquared > 1f ? away.Normal : Vector3.Forward;
					_fleeTarget = FindSafeFleePoint( ply.WorldPosition, awayDir );
					_fleeUntil = Time.Now + Game.Random.Float( 2.0f, 3.5f );
				}
				_moveTarget = _fleeTarget;
			}
			else
			{
				_fleeUntil = 0f;
				State = ZBotState.Combat;
				_moveTarget = enemyPos;
			}
			UpdateFlashlight( ply, gm );
			return;
		}

		// 5. Sensors: acoustic awareness (no early exit before DM zone!), corpse discovery, social head-gaze & flashlight
		bool socialMode = IsSocialStealthMode( mode, gm );
		PollSoundEvents( ply, mode, gm, attackAllowed );
		PollCorpses( ply, mode );
		UpdateSocialGaze( ply );
		UpdateFlashlight( ply, gm );

		if ( org.Blood < 3600f && org.WoundCount > 0 && string.IsNullOrEmpty( _pendingChatText ) )
		{
			bool hasBandage = false;
			for ( int i = 0; i < inv.Items.Count; i++ )
			{
				if ( inv.Items[i].WeaponId is "weapon_bandage_sh" or "weapon_bigbandage_sh" or "weapon_medkit_sh" ) { hasBandage = true; break; }
			}
			if ( !hasBandage )
				QueueBotChat( ChatHealNeedRu, ChatHealNeedEn, 0.14f );
		}

		// 6. DM shrinking zone pull (STRICT highest out-of-combat movement priority — always overrides Flee/Chase/Investigate!)
		if ( mode == ZGameModeId.DM && gm is not null && gm.ZoneRadius > 60f )
		{
			float distCenter = ply.WorldPosition.WithZ( 0f ).Distance( gm.ZoneCenter.WithZ( 0f ) );
			if ( distCenter > gm.ZoneRadius * 0.82f )
			{
				_inZoneEscape = true;
				_investigateUntil = 0f;
				_idleUntil = 0f;
				_fleeUntil = 0f;
				State = ZBotState.Patrol;
				_moveTarget = gm.ZoneCenter;
				return;
			}
		}

		// 7. Persistent noise/danger flee
		if ( Time.Now < _fleeUntil && _fleeTarget != Vector3.Zero )
		{
			if ( ply.WorldPosition.WithZ( 0f ).Distance( _fleeTarget.WithZ( 0f ) ) > 64f )
			{
				State = ZBotState.Flee;
				_moveTarget = _fleeTarget;
				return;
			}
			_fleeUntil = 0f;
		}

		// 8. Brief pursuit toward last known enemy position if recently lost LOS (skip in DM if outside safe zone)
		_holdingAngle = false;
		if ( attackAllowed && _lastCombatEnemy.IsValid() && Time.Now - _lastEnemySeenAt < 5.0f )
		{
			bool insideDmZone = mode != ZGameModeId.DM || gm is null || gm.ZoneRadius <= 60f
				|| _lastKnownEnemyPos.WithZ( 0f ).Distance( gm.ZoneCenter.WithZ( 0f ) ) <= gm.ZoneRadius * 0.92f;
			float distLast = ply.WorldPosition.WithZ( 0f ).Distance( _lastKnownEnemyPos.WithZ( 0f ) );
			float sinceSeen = Time.Now - _lastEnemySeenAt;
			if ( insideDmZone && (distLast > 60f || sinceSeen < 0.85f) )
			{
				_holdingAngle = sinceSeen < 0.85f && inv.ActiveDef is { IsFirearm: true };
				State = ZBotState.Chase;
				_moveTarget = _lastKnownEnemyPos;
				return;
			}
			if ( distLast <= 60f && sinceSeen >= 0.85f )
			{
				_lastCombatEnemy = null;
				_holdingAngle = false;
			}
		}

		// 9. Mode Objectives: Counter-Strike bomb plant/defuse & Homicide Traitor stealth Ambush
		if ( TryCStrikeBombObjective( ply, mode, gm ) )
			return;
		if ( TryTraitorAmbush( ply, inv, wep, mode, gm, attackAllowed ) )
			return;

		// 10. Sound-triggered cautious investigation (skip in DM if outside zone; no idle pause in action modes)
		if ( Time.Now < _investigateUntil && _investigatePos != Vector3.Zero )
		{
			bool invInsideZone = mode != ZGameModeId.DM || gm is null || gm.ZoneRadius <= 60f
				|| _investigatePos.WithZ( 0f ).Distance( gm.ZoneCenter.WithZ( 0f ) ) <= gm.ZoneRadius * 0.90f;
			if ( !invInsideZone )
			{
				_investigateUntil = 0f;
				_investigateNear = false;
			}
			else
			{
				float dInv = ply.WorldPosition.WithZ( 0f ).Distance( _investigatePos.WithZ( 0f ) );
				if ( dInv > 72f )
				{
					State = ZBotState.Investigate;
					_investigateNear = dInv < 260f;
					_moveTarget = _investigatePos;
					return;
				}
				_investigateUntil = 0f;
				_investigateNear = false;
				if ( socialMode )
					_idleUntil = Time.Now + Game.Random.Float( 1.8f, 3.6f );
			}
		}
		else
		{
			_investigateNear = false;
		}

		// 5. Look for nearby loot if unarmed (skip in peaceful Sandbox so bots don't steal player-dropped test items)
		bool canLoot = mode is ZGameModeId.Homicide or ZGameModeId.Superfighters || (mode == ZGameModeId.Sandbox && SandboxCombat);
		bool unarmed = true;
		for ( int i = 0; i < inv.Items.Count; i++ )
		{
			if ( ZWeaponDatabase.Get( inv.Items[i].WeaponId ) is { IsFirearm: true } )
			{
				unarmed = false;
				break;
			}
		}
		if ( unarmed && canLoot )
		{
			if ( Time.Now >= _ignoredLootUntil ) _ignoredLoot = null;
			ZWorldPickup bestLoot = null;
			float bestLootDistSq = 460f * 460f;
			var pickups = ZWorldPickup.GetAllInScene( Scene );
			var myPos = ply.WorldPosition;
			for ( int i = 0; i < pickups.Count; i++ )
			{
				var p = pickups[i];
				if ( !p.IsValid() || p == _ignoredLoot || p.Kind == "ammo" ) continue;
				float dSq = p.WorldPosition.DistanceSquared( myPos );
				if ( dSq < bestLootDistSq ) { bestLootDistSq = dSq; bestLoot = p; }
			}
			_lootTarget = bestLoot;
			if ( _lootTarget.IsValid() )
			{
				State = ZBotState.Loot;
				_moveTarget = _lootTarget.WorldPosition;
				if ( ply.WorldPosition.DistanceSquared( _lootTarget.WorldPosition ) < 76f * 76f )
				{
					_lootTarget.TryPickup( ply );
					_lootTarget = null;
					_pathPoints.Clear();
				}
				return;
			}
		}
		else
		{
			_lootTarget = null;
		}

		// 12. Natural Idle pauses ONLY in social/stealth modes; action/arena modes stay active and sweep
		if ( inv.ActiveDef?.Category == ZWeaponCategory.Hands && wep.FistsRaised )
			wep.FistsRaised = false;

		if ( socialMode )
		{
			if ( Time.Now < _idleUntil )
			{
				State = ZBotState.Idle;
				_moveTarget = ply.WorldPosition;
				if ( Time.Now >= _nextIdleLookShift )
				{
					_nextIdleLookShift = Time.Now + Game.Random.Float( 1.2f, 2.6f );
					_idleLookYawOffset = Game.Random.Float( -38f, 38f );
					_idleLookPitchOffset = Game.Random.Float( -10f, 8f );
				}
				return;
			}

			if ( _moveTarget != Vector3.Zero && ply.WorldPosition.WithZ( 0f ).Distance( _moveTarget.WithZ( 0f ) ) < 72f )
			{
				if ( Time.Now >= _nextIdlePauseAt || (_archetype is ZBotArchetype.Cautious or ZBotArchetype.Nervous && Game.Random.Float() < 0.45f) )
				{
					_idleUntil = Time.Now + Game.Random.Float( 1.8f, 5.2f );
					_nextIdlePauseAt = _idleUntil + Game.Random.Float( 12f, 28f );
					_nextIdleLookShift = 0f;
					State = ZBotState.Idle;
					_moveTarget = ply.WorldPosition;
					return;
				}
			}
		}
		else
		{
			_idleUntil = 0f;
		}

		State = ZBotState.Patrol;
		if ( !_hasSpottedEnemy && !_openingSpawnReached && IsOpeningPushMode( mode ) && gm?.State != ZRoundState.Waiting )
		{
			if ( !_hasOpeningSpawnTarget )
			{
				if ( TryPickEnemySpawnTarget( ply, mode, gm, out var openPos ) )
				{
					_openingSpawnTarget = openPos;
					_hasOpeningSpawnTarget = true;
				}
				else
				{
					_openingSpawnReached = true;
				}
			}

			if ( _hasOpeningSpawnTarget )
			{
				bool outOfDmZone = mode == ZGameModeId.DM && gm is not null && gm.ZoneRadius > 60f
					&& _openingSpawnTarget.WithZ( 0f ).Distance( gm.ZoneCenter.WithZ( 0f ) ) > gm.ZoneRadius * 0.90f;
				if ( outOfDmZone )
				{
					_hasOpeningSpawnTarget = false;
					_openingSpawnReached = true;
				}
				else if ( ply.WorldPosition.WithZ( 0f ).Distance( _openingSpawnTarget.WithZ( 0f ) ) < 140f )
				{
					_openingSpawnReached = true;
				}
				else
				{
					_moveTarget = _openingSpawnTarget;
					return;
				}
			}
		}

		if ( Time.Now >= _nextWander || _moveTarget == Vector3.Zero || ply.WorldPosition.WithZ( 0f ).Distance( _moveTarget.WithZ( 0f ) ) < 72f )
		{
			PickNewWanderTarget( ply, mode );
		}
	}

	private static bool IsSocialStealthMode( ZGameModeId mode, ZGameManager gm )
	{
		return gm?.State == ZRoundState.Waiting
			|| mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear or ZGameModeId.Pathowogen or ZGameModeId.Sandbox;
	}

	private static bool HasAnyFirearm( ZInventory inv )
	{
		if ( !inv.IsValid() ) return false;
		for ( int i = 0; i < inv.Items.Count; i++ )
		{
			if ( ZWeaponDatabase.Get( inv.Items[i].WeaponId ) is { IsFirearm: true } ) return true;
		}
		return false;
	}

	private bool PollSoundEvents( ZPlayer ply, ZGameModeId mode, ZGameManager gm, bool attackAllowed )
	{
		if ( _lastSeenSoundSeq >= _soundSeq ) return false;
		var myPos = ply.WorldPosition;
		float now = Time.Now;
		bool isTeamMode = mode is ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.GangWars or ZGameModeId.Riot or ZGameModeId.CrisisResponse or ZGameModeId.Defense or ZGameModeId.Coop;
		bool unarmed = true;
		if ( ply.Inventory.IsValid() )
		{
			for ( int i = 0; i < ply.Inventory.Items.Count; i++ )
			{
				var d = ZWeaponDatabase.Get( ply.Inventory.Items[i].WeaponId );
				if ( d is { IsFirearm: true } || d?.Category == ZWeaponCategory.Melee ) { unarmed = false; break; }
			}
		}

		int newest = _soundSeq;
		for ( int idx = 0; idx < SoundRingSize; idx++ )
		{
			var ev = _soundRing[idx];
			if ( ev.Scene != Scene || ev.Seq <= _lastSeenSoundSeq || now - ev.Time > 3.0f ) continue;
			if ( ev.Source == ply ) continue;

			float dSq = ev.Pos.DistanceSquared( myPos );
			if ( dSq > ev.RadiusSq ) continue;

			if ( ev.Kind == ZBotSoundKind.BombBeep )
			{
				_alertUntil = MathF.Max( _alertUntil, now + 10f );
				continue;
			}

			// Ignore friendly gunfire in organized team modes
			if ( isTeamMode && ev.Kind is ZBotSoundKind.Gunshot or ZBotSoundKind.SuppressedShot && ev.Source.IsValid() && ev.Source.Team == ply.Team && ply.Team != ZTeam.None )
				continue;

			bool loud = ev.Kind is ZBotSoundKind.Gunshot or ZBotSoundKind.Explosion or ZBotSoundKind.DoorBreach or ZBotSoundKind.Scream;
			if ( !loud && dSq > 260f * 260f ) continue;

			// Startled gaze glance toward close shot/explosion
			if ( dSq < 850f * 850f )
			{
				_glancePos = ev.Pos + Vector3.Up * 36f;
				_glanceUntil = MathF.Max( _glanceUntil, now + Game.Random.Float( 1.2f, 2.2f ) );
			}

			_alertUntil = MathF.Max( _alertUntil, now + 14f );
			if ( mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear && ev.Kind is ZBotSoundKind.Gunshot or ZBotSoundKind.Explosion )
			{
				if ( ply.Role == ZRole.Traitor )
					QueueBotChat( ChatTraitorBluffRu, ChatTraitorBluffEn, 0.08f );
				else
					QueueBotChat( ChatGunshotRu, ChatGunshotEn, 0.12f );
			}

			bool shouldFleeNoise = attackAllowed && ev.Kind is ZBotSoundKind.Gunshot or ZBotSoundKind.Explosion
				&& dSq < 520f * 520f
				&& ((unarmed && ply.Role == ZRole.Innocent && mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear)
					|| (_archetype == ZBotArchetype.Nervous && unarmed));
			if ( shouldFleeNoise )
			{
				var away = (myPos - ev.Pos).WithZ( 0f );
				var awayDir = away.LengthSquared > 1f ? away.Normal : Vector3.Forward;
				_fleeTarget = FindSafeFleePoint( myPos, awayDir );
				_fleeUntil = now + Game.Random.Float( 3.0f, 5.5f );
				_investigateUntil = 0f;
				_idleUntil = 0f;
				_moveTarget = _fleeTarget;
				State = ZBotState.Flee;
				_lastSeenSoundSeq = newest;
				return true;
			}

			if ( ev.Kind is ZBotSoundKind.Gunshot or ZBotSoundKind.Explosion or ZBotSoundKind.DoorBreach or ZBotSoundKind.Scream )
			{
				float chance = _archetype is ZBotArchetype.Aggressive or ZBotArchetype.Tactical ? 0.85f : 0.45f;
				if ( mode == ZGameModeId.Sandbox && !SandboxCombat ) chance *= 0.25f;
				if ( Game.Random.Float() < chance )
				{
					_investigatePos = ev.Pos + new Vector3( Game.Random.Float( -55f, 55f ), Game.Random.Float( -55f, 55f ), 0f );
					_investigateUntil = now + Game.Random.Float( 7f, 12f );
					_idleUntil = 0f;
				}
			}
		}
		_lastSeenSoundSeq = newest;
		return false;
	}

	private void PollCorpses( ZPlayer ply, ZGameModeId mode )
	{
		if ( Time.Now < _nextCorpseScanAt ) return;
		_nextCorpseScanAt = Time.Now + 1.25f;
		var corpses = ZCorpse.GetAllInScene( Scene );
		if ( corpses.Count == 0 ) return;

		var eye = ply.GetEyeTransform().Position;
		for ( int i = 0; i < corpses.Count; i++ )
		{
			var c = corpses[i];
			if ( !c.IsValid() ) continue;
			var cid = c.GameObject.Id;
			if ( _seenCorpseIds.Contains( cid ) ) continue;
			var cPos = c.GetCenter();
			float dSq = eye.DistanceSquared( cPos );
			if ( dSq > 420f * 420f ) continue;
			if ( !HasLineOfSight( ply, eye, cPos + Vector3.Up * 8f, MathF.Sqrt( dSq ) ) ) continue;

			_seenCorpseIds.Add( cid );
			_glancePos = cPos;
			_glanceUntil = Time.Now + Game.Random.Float( 1.2f, 2.2f );
			_alertUntil = MathF.Max( _alertUntil, Time.Now + 18f );
			if ( mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear )
			{
				_idleUntil = MathF.Max( _idleUntil, Time.Now + Game.Random.Float( 0.9f, 1.8f ) );
				if ( ply.Role == ZRole.Traitor )
					QueueBotChat( ChatTraitorBluffRu, ChatTraitorBluffEn, 0.12f );
				else
					QueueBotChat( ChatCorpseRu, ChatCorpseEn, 0.22f );
			}
			break;
		}
	}

	private void UpdateSocialGaze( ZPlayer ply )
	{
		if ( Time.Now < _nextSocialGazeAt ) return;
		_nextSocialGazeAt = Time.Now + 0.85f;
		if ( State is ZBotState.Combat or ZBotState.Chase or ZBotState.DefuseBomb )
		{
			_ambientLookX = 0f;
			_ambientLookY = 0f;
			return;
		}
		if ( Time.Now < _glanceUntil ) return;

		var eye = ply.GetEyeTransform().Position;
		ZPlayer nearest = null;
		float bestSq = 240f * 240f;
		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var p = players[i];
			if ( !p.IsValid() || p == ply || !p.Organism.IsValid() || !p.Organism.Alive ) continue;
			float dSq = eye.DistanceSquared( p.GetEyeTransform().Position );
			if ( dSq < bestSq ) { bestSq = dSq; nearest = p; }
		}
		if ( nearest.IsValid() && Game.Random.Float() < 0.55f )
		{
			var targetEye = nearest.GetEyeTransform().Position;
			if ( HasLineOfSight( ply, eye, targetEye, MathF.Sqrt( bestSq ) ) )
			{
				// Head-only ambient look (never hijacks _desiredEyeAngles body facing while moving!)
				var toPeer = (targetEye - eye).Normal;
				float yawDiff = ZMath.AngleDifference( Rotation.LookAt( toPeer, Vector3.Up ).Angles().yaw, ply.SyncedEyeAngles.yaw );
				_ambientLookX = Math.Clamp( -yawDiff * 0.6f, -26f, 26f );
				_ambientLookY = Game.Random.Float( -5f, 6f );
				return;
			}
		}
		_ambientLookX = Game.Random.Float( -8f, 8f );
		_ambientLookY = Game.Random.Float( -4f, 4f );
	}

	private void UpdateFlashlight( ZPlayer ply, ZGameManager gm )
	{
		if ( Time.Now < _nextFlashlightCheckAt ) return;
		_nextFlashlightCheckAt = Time.Now + 1.5f;
		if ( !ply.Inventory.IsValid() ) return;
		bool canLight = ply.Inventory.CanUseHandheldFlashlight();
		bool isDark = gm is not null && gm.TimeOfDay is ZTimeOfDay.Night or ZTimeOfDay.DarkFog or ZTimeOfDay.Dusk;
		bool stealth = State is ZBotState.Ambush or ZBotState.Flee || (ply.Role == ZRole.Traitor && State is ZBotState.Investigate);
		bool wantOn = canLight && isDark && !stealth && !ply.Organism.Otrub;
		if ( ply.FlashlightOn != wantOn )
			ply.FlashlightOn = wantOn;
	}

	private bool TryCStrikeBombObjective( ZPlayer ply, ZGameModeId mode, ZGameManager gm )
	{
		if ( mode != ZGameModeId.CStrike || gm?.State != ZRoundState.Active ) return false;
		var bomb = ZBombEntity.FindActiveInScene( Scene );
		if ( !bomb.IsValid() ) return false;

		var myPos = ply.WorldPosition;
		if ( ply.Team == ZTeam.Terrorist )
		{
			if ( !bomb.IsPlanted )
			{
				var carrier = bomb.BotCarrier;
				if ( carrier is null || carrier == ply )
				{
					EnsureMapCaches( Scene );
					if ( !_hasChosenBombSite )
					{
						_hasChosenBombSite = true;
						_chosenBombSite = _cachedBombSites.Count > 0
							? _cachedBombSites[Game.Random.Int( 0, _cachedBombSites.Count - 1 )].WorldPosition
							: gm.ZoneCenter;
					}
					State = ZBotState.PlantBomb;
					if ( carrier != ply && myPos.DistanceSquared( bomb.WorldPosition ) > 68f * 68f )
					{
						_moveTarget = bomb.WorldPosition;
						return true;
					}
					if ( bomb.BotCarryStep( ply ) )
					{
						float distSite = myPos.WithZ( 0f ).Distance( _chosenBombSite.WithZ( 0f ) );
						if ( distSite <= 195f )
						{
							_moveTarget = myPos;
							if ( bomb.BotPlant( ply ) )
							{
								_hasChosenBombSite = false;
								QueueBotChat( ChatBombPlantedRu, ChatBombPlantedEn, 0.65f, preferRadio: true );
								State = ZBotState.Patrol;
							}
							return true;
						}
						_moveTarget = _chosenBombSite;
						return true;
					}
				}
				else
				{
					// Escort the bomb carrier naturally
					float dCarrier = myPos.Distance( carrier.WorldPosition );
					if ( dCarrier > 260f )
					{
						State = ZBotState.Patrol;
						_moveTarget = carrier.WorldPosition + new Vector3( Game.Random.Float( -110f, 110f ), Game.Random.Float( -110f, 110f ), 0f );
						return true;
					}
				}
			}
			else
			{
				// Guard the planted bomb
				float dBomb = myPos.Distance( bomb.WorldPosition );
				if ( dBomb > 380f || dBomb < 140f )
				{
					State = ZBotState.Patrol;
					float ang = Game.Random.Float( 0f, MathF.PI * 2f );
					_moveTarget = bomb.WorldPosition + new Vector3( MathF.Cos( ang ) * 240f, MathF.Sin( ang ) * 240f, 0f );
					return true;
				}
			}
		}
		else if ( ply.Team == ZTeam.Police && bomb.IsPlanted )
		{
			float myDistSq = myPos.DistanceSquared( bomb.WorldPosition );
			var curDefuser = bomb.BotDefuser;
			bool amClosest = true;
			if ( curDefuser.IsValid() && curDefuser != ply && curDefuser.Organism is { Alive: true, Otrub: false } )
			{
				amClosest = false;
			}
			else
			{
				var players = ZPlayer.GetAllInScene( Scene );
				for ( int i = 0; i < players.Count; i++ )
				{
					var p = players[i];
					if ( !p.IsValid() || p == ply || p.Team != ZTeam.Police || !p.Organism.IsValid() || !p.Organism.Alive || p.Organism.Otrub ) continue;
					if ( p.WorldPosition.DistanceSquared( bomb.WorldPosition ) + 200f < myDistSq )
					{
						amClosest = false;
						break;
					}
				}
			}

			if ( amClosest )
			{
				State = ZBotState.DefuseBomb;
				_moveTarget = bomb.WorldPosition;
				if ( myDistSq <= 68f * 68f && !_announcedBombAction )
				{
					_announcedBombAction = true;
					QueueBotChat( ChatBombDefuseRu, ChatBombDefuseEn, 0.55f, preferRadio: true );
				}
				return true;
			}

			// Escort / cover the defuser near the bomb
			if ( myDistSq > 360f * 360f )
			{
				State = ZBotState.Patrol;
				float ang = Game.Random.Float( 0f, MathF.PI * 2f );
				_moveTarget = bomb.WorldPosition + new Vector3( MathF.Cos( ang ) * 220f, MathF.Sin( ang ) * 220f, 0f );
				return true;
			}
		}

		return false;
	}

	private bool TryTraitorAmbush( ZPlayer ply, ZInventory inv, ZWeaponController wep, ZGameModeId mode, ZGameManager gm, bool attackAllowed )
	{
		if ( mode is not (ZGameModeId.Homicide or ZGameModeId.HomicideFear) || ply.Role != ZRole.Traitor || !attackAllowed )
		{
			_ambushTarget = null;
			return false;
		}
		float elapsed = Time.Now - (gm?.RoundStartTime ?? Time.Now);
		var myPos = ply.WorldPosition;
		var players = ZPlayer.GetAllInScene( Scene );

		int nearWitnesses = 0;
		for ( int i = 0; i < players.Count; i++ )
		{
			var w = players[i];
			if ( !w.IsValid() || w == ply || w.Role == ZRole.Traitor || !w.Organism.IsValid() || !w.Organism.Alive || w.Organism.Otrub ) continue;
			if ( w.WorldPosition.DistanceSquared( myPos ) < 360f * 360f ) nearWitnesses++;
		}

		// Open combat phase after 45s (or when provoked) is handled directly by FindBestEnemy
		if ( elapsed >= 45f || _provokedBy.IsValid() )
		{
			_ambushTarget = null;
			return false;
		}

		// Early round or surrounded by crowd: stay holstered & blend in!
		if ( elapsed < 10f || nearWitnesses >= 2 )
		{
			if ( inv.ActiveIndex != 0 ) inv.SelectHands();
			_ambushTarget = null;
			return false;
		}

		// Keep current ambush target while alive & isolated
		if ( _ambushTarget.IsValid() && (!_ambushTarget.Organism.IsValid() || !_ambushTarget.Organism.Alive || _ambushTarget.Organism.Otrub) )
			_ambushTarget = null;

		if ( !_ambushTarget.IsValid() )
		{
			float bestDistSq = 950f * 950f;
			ZPlayer bestVictim = null;
			for ( int i = 0; i < players.Count; i++ )
			{
				var v = players[i];
				if ( !v.IsValid() || v == ply || v.Role == ZRole.Traitor || !v.Organism.IsValid() || !v.Organism.Alive || v.Organism.Otrub || v.Organism.Handcuffed ) continue;
				int wCount = 0;
				var vPos = v.WorldPosition;
				for ( int j = 0; j < players.Count; j++ )
				{
					var w = players[j];
					if ( !w.IsValid() || w == ply || w == v || w.Role == ZRole.Traitor || !w.Organism.IsValid() || !w.Organism.Alive || w.Organism.Otrub ) continue;
					if ( w.WorldPosition.DistanceSquared( vPos ) < 340f * 340f ) { wCount++; break; }
				}
				if ( wCount > 0 ) continue;
				float dSq = myPos.DistanceSquared( vPos );
				if ( dSq < bestDistSq ) { bestDistSq = dSq; bestVictim = v; }
			}
			_ambushTarget = bestVictim;
		}

		if ( !_ambushTarget.IsValid() ) return false;

		var tPos = GetPlayerCenter( _ambushTarget );
		float dist = myPos.Distance( tPos );
		bool hasGun = HasAnyFirearm( inv );
		float engageDist = hasGun ? 240f : 115f;
		if ( dist <= engageDist && nearWitnesses <= 1 && HasTargetLineOfSight( ply, ply.GetEyeTransform().Position, _ambushTarget ) )
		{
			SelectBestWeapon( ply, dist, mode );
			_enemy = _ambushTarget;
			_lastCombatEnemy = _ambushTarget;
			_hasSpottedEnemy = true;
			_holdingAngle = false;
			_lastKnownEnemyPos = tPos;
			_lastEnemySeenAt = Time.Now;
			_ambushTarget = null;
			_combatReactionUntil = Time.Now + RollReactionDelay() * 0.7f;
			BeginAimAcquisition( 0.85f );
			State = ZBotState.Combat;
			_moveTarget = tPos;
			return true;
		}

		// Stalk casually with bare hands until close & isolated
		if ( inv.ActiveIndex != 0 ) inv.SelectHands();
		if ( ply.FlashlightOn ) ply.FlashlightOn = false;
		State = ZBotState.Ambush;
		_moveTarget = tPos;
		return true;
	}

	private void PickNewWanderTarget( ZPlayer ply, ZGameModeId mode )
	{
		_nextWander = Time.Now + Game.Random.Float( 5f, 9f );
		_pathPoints.Clear();
		_pathIndex = 0;

		var pos = ply.WorldPosition;

		// Soft squad cohesion in team modes & organic social clustering in Waiting / calm Homicide
		var gm = ZGameManager.Current;
		bool socialMode = IsSocialStealthMode( mode, gm );
		bool isTeamCoopMode = mode is ZGameModeId.TDM or ZGameModeId.GangWars or ZGameModeId.Riot or ZGameModeId.CrisisResponse or ZGameModeId.Defense or ZGameModeId.Coop;
		if ( isTeamCoopMode && ply.Team != ZTeam.None && Game.Random.Float() < (mode == ZGameModeId.Coop && ply.Team == ZTeam.Rebel ? 0.65f : 0.45f) )
		{
			ZPlayer squadMate = null;
			var players = ZPlayer.GetAllInScene( Scene );
			int count = 0;
			for ( int i = 0; i < players.Count; i++ )
			{
				var p = players[i];
				if ( !p.IsValid() || p == ply || p.Team != ply.Team || !p.Organism.IsValid() || !p.Organism.Alive ) continue;
				if ( p.WorldPosition.DistanceSquared( pos ) < 220f * 220f ) continue;
				count++;
				if ( !p.IsBot && Game.Random.Float() < 0.7f ) { squadMate = p; break; }
				if ( Game.Random.Int( 0, count - 1 ) == 0 ) squadMate = p;
			}
			if ( squadMate.IsValid() )
			{
				float ang = Game.Random.Float( 0f, MathF.PI * 2f );
				float rad = Game.Random.Float( 140f, 320f );
				_moveTarget = squadMate.WorldPosition + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 0f );
				return;
			}
		}
		else if ( socialMode && (gm?.State == ZRoundState.Waiting || (mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear && Time.Now > _alertUntil)) && Game.Random.Float() < 0.28f )
		{
			var players = ZPlayer.GetAllInScene( Scene );
			ZPlayer social = null;
			int cnt = 0;
			for ( int i = 0; i < players.Count; i++ )
			{
				var p = players[i];
				if ( !p.IsValid() || p == ply || !p.Organism.IsValid() || !p.Organism.Alive ) continue;
				if ( p.WorldPosition.DistanceSquared( pos ) < 140f * 140f ) continue;
				cnt++;
				if ( Game.Random.Int( 0, cnt - 1 ) == 0 ) social = p;
			}
			if ( social.IsValid() )
			{
				float ang = Game.Random.Float( 0f, MathF.PI * 2f );
				float rad = Game.Random.Float( 110f, 220f );
				_moveTarget = social.WorldPosition + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 0f );
				return;
			}
		}

		// Soft imprecise enemy-area sweep in DM, arenas & combat modes when no contact for >4.5s (no wallhack!)
		if ( !socialMode && Time.Now - _lastEnemySeenAt > 4.5f && Time.Now >= _lastCombatSweepAt )
		{
			bool isFfaArena = mode is ZGameModeId.DM or ZGameModeId.Superfighters or ZGameModeId.ScugArena or ZGameModeId.HL2DM;
			float sweepChance = isFfaArena ? 0.80f : 0.55f;
			if ( Game.Random.Float() < sweepChance && TryPickCombatSweepTarget( ply, mode, gm, out var sweepPos ) )
			{
				_lastCombatSweepAt = Time.Now + Game.Random.Float( 3.0f, 5.5f );
				_moveTarget = sweepPos;
				return;
			}
		}

		// Prefer NavMesh random point when NavMesh is active
		if ( IsNavMeshReady() && Game.Random.Float() < 0.6f )
		{
			try
			{
				var rnd = Scene.NavMesh.GetRandomPoint( pos, 680f );
				if ( rnd.HasValue && rnd.Value.DistanceSquared( pos ) > 120f * 120f )
				{
					_moveTarget = rnd.Value;
					return;
				}
			}
			catch { }
		}

		EnsureMapCaches( Scene );
		if ( _cachedSpawns.Count > 0 && Game.Random.Float() < 0.8f )
		{
			ZSpawnPoint pickFar = null;
			int farCount = 0;
			ZSpawnPoint pickAny = null;
			int anyCount = 0;
			for ( int i = 0; i < _cachedSpawns.Count; i++ )
			{
				var s = _cachedSpawns[i];
				if ( !s.IsValid() || !s.Active ) continue;
				anyCount++;
				if ( Game.Random.Int( 0, anyCount - 1 ) == 0 ) pickAny = s;
				if ( s.WorldPosition.DistanceSquared( pos ) > 120f * 120f )
				{
					farCount++;
					if ( Game.Random.Int( 0, farCount - 1 ) == 0 ) pickFar = s;
				}
			}
			var pick = pickFar ?? pickAny;
			if ( pick.IsValid() )
			{
				_moveTarget = pick.WorldPosition;
				return;
			}
		}

		// Ray-validate fallback wander targets (waist clearance + solid walkable floor) so bots never target inside walls
		Vector3 bestFallback = pos;
		float bestFallbackDist = 0f;
		var waist = pos + Vector3.Up * 36f;
		for ( int attempt = 0; attempt < 6; attempt++ )
		{
			float ang = Game.Random.Float( 0f, MathF.PI * 2f );
			float wantDist = Game.Random.Float( 160f, 380f );
			var dir = new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0f );
			var wallTr = Scene.Trace.Ray( waist, waist + dir * wantDist )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			float safeDist = wallTr.Hit ? MathF.Max( 0f, wallTr.Distance - 36f ) : wantDist;
			if ( safeDist < 72f ) continue;

			var cand = pos + dir * safeDist;
			var floorTr = Scene.Trace.Ray( cand + Vector3.Up * 48f, cand - Vector3.Up * 96f )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			if ( !floorTr.Hit || floorTr.StartedSolid || floorTr.Normal.z < 0.65f ) continue;

			if ( safeDist > bestFallbackDist )
			{
				bestFallbackDist = safeDist;
				bestFallback = floorTr.HitPosition;
				if ( safeDist >= 180f ) break;
			}
		}
		_moveTarget = bestFallbackDist > 0f ? bestFallback : pos;
	}

	private bool TryPickCombatSweepTarget( ZPlayer ply, ZGameModeId mode, ZGameManager gm, out Vector3 sweepPos )
	{
		sweepPos = Vector3.Zero;
		var myPos = ply.WorldPosition;
		bool checkDmZone = mode == ZGameModeId.DM && gm is not null && gm.ZoneRadius > 60f;
		var zcFlat = checkDmZone ? gm.ZoneCenter.WithZ( 0f ) : Vector3.Zero;
		float maxEnemyZoneDist = checkDmZone ? gm.ZoneRadius * 0.95f : float.MaxValue;

		ZPlayer best1 = null;
		float d1 = float.MaxValue;
		ZPlayer best2 = null;
		float d2 = float.MaxValue;

		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var other = players[i];
			if ( !other.IsValid() || other == ply || !other.Organism.IsValid() || !other.Organism.Alive || other.Organism.Otrub ) continue;
			if ( !ZMath.AreEnemies( ply.Team, other.Team, ply.Role, other.Role, mode ) ) continue;
			var oPos = other.WorldPosition;
			if ( checkDmZone && oPos.WithZ( 0f ).Distance( zcFlat ) > maxEnemyZoneDist ) continue;
			float dSq = myPos.DistanceSquared( oPos );
			if ( dSq < d1 )
			{
				best2 = best1; d2 = d1;
				best1 = other; d1 = dSq;
			}
			else if ( dSq < d2 )
			{
				best2 = other; d2 = dSq;
			}
		}

		var pick = (best2.IsValid() && Game.Random.Float() < 0.35f) ? best2 : best1;
		if ( !pick.IsValid() ) return false;

		float ang = Game.Random.Float( 0f, MathF.PI * 2f );
		float rad = Game.Random.Float( 200f, 350f );
		var rawArea = pick.WorldPosition + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 0f );

		if ( checkDmZone )
		{
			var fromCenter = rawArea.WithZ( 0f ) - zcFlat;
			float safeLim = gm.ZoneRadius * 0.85f;
			if ( fromCenter.Length > safeLim && fromCenter.LengthSquared > 1f )
			{
				var clampedFlat = zcFlat + fromCenter.Normal * safeLim;
				rawArea = new Vector3( clampedFlat.x, clampedFlat.y, rawArea.z );
			}
		}

		if ( IsNavMeshReady() )
		{
			try
			{
				var navPt = Scene.NavMesh.GetRandomPoint( rawArea, 140f );
				if ( navPt.HasValue )
				{
					sweepPos = navPt.Value;
					return true;
				}
			}
			catch { }
		}

		sweepPos = rawArea;
		return true;
	}

	private Vector3 FindSafeFleePoint( Vector3 pos, Vector3 awayDir )
	{
		var fallback = pos + awayDir * 420f;
		if ( IsNavMeshReady() )
		{
			try
			{
				var pt = Scene.NavMesh.GetRandomPoint( fallback, 220f );
				if ( pt.HasValue ) return pt.Value;
			}
			catch { }
		}
		return fallback;
	}

	private void RestorePreHealWeapon( ZInventory inv )
	{
		if ( _preHealWeaponIdx >= 0 && _preHealWeaponIdx < inv.Items.Count )
		{
			var d = ZWeaponDatabase.Get( inv.Items[_preHealWeaponIdx].WeaponId );
			if ( d is not null && d.Category != ZWeaponCategory.Medicine && inv.ActiveIndex != _preHealWeaponIdx )
				inv.SelectIndex( _preHealWeaponIdx );
		}
		_preHealWeaponIdx = -1;
	}

	private bool TryBeginSelfMedical( ZPlayer ply, ZOrganism org, ZInventory inv )
	{
		if ( org.Handcuffed || (org.LArmAmputated && org.RArmAmputated) ) return false;

		ZWeaponItem Pick( Func<ZWeaponItem, bool> pred ) => inv.Items.FirstOrDefault( pred );

		bool StartMed( ZWeaponItem med, int medMode = 0 )
		{
			if ( med is null ) return false;
			int idx = inv.Items.IndexOf( med );
			if ( idx < 0 ) return false;
			_preHealWeaponIdx = inv.ActiveIndex;
			med.MedMode = medMode;
			if ( inv.ActiveIndex != idx ) inv.SelectIndex( idx );
			_pendingMedItem = med;
			_pendingMedMode = medMode;
			_pendingDislocation = null;
			_healApplyAt = Time.Now + 0.85f;
			return true;
		}

		// 1. Limb arterial bleeding (never self-tourniquet the neck artery, which suffocates!)
		bool limbArtery = org.LArmArtery || org.RArmArtery || org.LLegArtery || org.RLegArtery;
		if ( limbArtery )
		{
			var tq = Pick( i => i.WeaponId == "weapon_tourniquet" && i.MedPool >= 1f );
			if ( tq is not null ) return StartMed( tq );
			var mk = Pick( i => i.WeaponId == "weapon_medkit_sh" && i.MedSub3 > 0f );
			if ( mk is not null ) return StartMed( mk, 3 );
		}

		// 2. Pneumothorax (ONLY when a lung is actually punctured and no needle is active!)
		if ( org.Pneumothorax > 0.1f && org.Needle <= 0f && (org.LungLPuncture >= 0.95f || org.LungRPuncture >= 0.95f) )
		{
			var ndl = Pick( i => i.WeaponId == "weapon_needle" && i.MedPool > 0f );
			if ( ndl is not null ) return StartMed( ndl );
			var mk = Pick( i => i.WeaponId == "weapon_medkit_sh" && i.MedSub4 > 0f );
			if ( mk is not null ) return StartMed( mk, 4 );
		}

		// 3. External wounds or splintable fractures (matching ZOrganism.Medical.cs splintCost & non-amputated checks!)
		bool hasExternalWounds = org.WoundCount > 0;
		bool hasSplintableFracture = org.Skull >= 0.6f
			|| org.Chest >= 1f
			|| (org.LLeg >= 1f && !org.LLegAmputated)
			|| (org.RLeg >= 1f && !org.RLegAmputated)
			|| (org.LArm >= 1f && !org.LArmAmputated)
			|| (org.RArm >= 1f && !org.RArmAmputated);
		if ( hasExternalWounds || hasSplintableFracture )
		{
			float minPool = hasExternalWounds ? 0.1f : (org.IsDoctor ? 5f : 25f);
			var band = Pick( i => (i.WeaponId is "weapon_bandage_sh" or "weapon_bigbandage_sh") && i.MedPool >= minPool );
			if ( band is not null ) return StartMed( band );
			var mk = Pick( i => i.WeaponId == "weapon_medkit_sh" && i.MedPool >= minPool );
			if ( mk is not null ) return StartMed( mk, 0 );
		}

		// 4. Internal bleeding (medkit tranexamic acid)
		if ( org.InternalBleed > org.InternalBleedHeal + 0.25f )
		{
			var mk = Pick( i => i.WeaponId == "weapon_medkit_sh" && i.MedSub2 > 0f );
			if ( mk is not null ) return StartMed( mk, 2 );
		}

		// 5. Blood loss (compatible blood bag only; crouching windup drops speed below 31 HU/s threshold!)
		if ( org.Blood < 3800f )
		{
			var bb = Pick( i => i.WeaponId == "weapon_bloodbag" && i.MedPool > 0.05f && ZMath.IsBloodCompatible( i.BloodBagType, org.BloodType ) );
			if ( bb is not null ) return StartMed( bb, 0 );
		}

		// 6. Opioid overdose reversal
		if ( org.Analgesia > 1.8f )
		{
			var nal = Pick( i => i.WeaponId == "weapon_naloxone" && i.MedPool > 0f );
			if ( nal is not null ) return StartMed( nal );
		}

		// 7. Severe pain (safe dose only — never overdose)
		if ( org.Pain > 45f && org.Analgesia < 0.5f )
		{
			var pk = Pick( i => (i.WeaponId is "weapon_painkillers" or "weapon_painkillers_tpik") && i.MedPool > 0f );
			if ( pk is not null ) return StartMed( pk );
			var mk = Pick( i => i.WeaponId == "weapon_medkit_sh" && i.MedSub1 > 0f );
			if ( mk is not null ) return StartMed( mk, 1 );
			var morph = Pick( i => i.WeaponId == "weapon_morphine" && i.MedPool > 0f );
			if ( morph is not null && org.Analgesia < 0.35f ) return StartMed( morph );
		}

		// 8. Joint dislocation recovery when out of combat
		if ( org.Pain <= 60f )
		{
			if ( org.LLegDislocation || org.RLegDislocation )
			{
				_preHealWeaponIdx = inv.ActiveIndex;
				_pendingMedItem = null;
				_pendingDislocation = ZDislocationPart.Leg;
				_healApplyAt = Time.Now + 0.75f;
				return true;
			}
			if ( org.LArmDislocation || org.RArmDislocation )
			{
				_preHealWeaponIdx = inv.ActiveIndex;
				_pendingMedItem = null;
				_pendingDislocation = ZDislocationPart.Arm;
				_healApplyAt = Time.Now + 0.75f;
				return true;
			}
		}

		return false;
	}

	private static bool UseBotMedicine( ZPlayer ply, ZOrganism org, ZInventory inv, ZWeaponController wep, ZWeaponItem med )
	{
		if ( med is null ) return false;
		// Prefer real HostPrimaryPressed so 1P/3P medical heal animations & gestures trigger authentically
		if ( ZGameManager.Current?.IsAttackLocked != true
			&& inv.ActiveItem == med
			&& Time.Now >= wep.NextFireTime
			&& !(org.RArmAmputated && inv.ActiveDef?.TwoHanded == true) )
		{
			wep.HostPrimaryPressed();
			return true;
		}
		if ( !org.ApplyMedicalItem( med, ply, out _ ) ) return false;
		if ( med.IsDepletedMedicine() ) inv.RemoveItem( med );
		else inv.PushSync();
		return true;
	}

	private void MaintainActiveFirearm( ZPlayer ply, ZInventory inv, ZWeaponController wep )
	{
		var curDef = inv.ActiveDef;
		var curItem = inv.ActiveItem;
		if ( curDef is not { IsFirearm: true } || curItem is null ) return;

		if ( curItem.FireMode == ZFireMode.Safe )
			wep.HostCycleFireMode();

		if ( wep.IsReloading || wep.ShootgunReloadUntil > Time.Now ) return;

		// Bolt-action / pump-action chamber cycling
		bool manualCycle = curDef.BoltAction || (ZWeaponExactData.TryGet( curDef.Id, out var ex ) && !ex.AutomaticDraw);
		if ( manualCycle && curDef.SupportsChamber && !curItem.Chambered && curItem.Clip > 0 )
		{
			ply.NetInputRun = false;
			wep.HostReloadOrCycle();
			return;
		}

		int reserve = inv.GetAmmo( curDef.AmmoType );
		if ( reserve <= 0 ) return;

		bool empty = curItem.Clip == 0 && !curItem.Chambered;
		bool lowOutOfCombat = State != ZBotState.Combat && curDef.ClipSize > 2 && curItem.Clip < curDef.ClipSize / 2;
		if ( empty || lowOutOfCombat )
		{
			ply.NetInputRun = false;
			wep.HostReloadOrCycle();
		}
	}

	private static bool IsOpeningPushMode( ZGameModeId mode )
	{
		return mode is ZGameModeId.DM or ZGameModeId.TDM or ZGameModeId.GangWars or ZGameModeId.Riot
			or ZGameModeId.HL2DM or ZGameModeId.CrisisResponse or ZGameModeId.Superfighters or ZGameModeId.ScugArena;
	}

	private Vector3 ClampAndSnapOpeningTarget( Vector3 raw, bool checkDmZone, ZGameManager gm, float snapRadius )
	{
		var candidate = raw;
		if ( checkDmZone )
		{
			var zcFlat = gm.ZoneCenter.WithZ( 0f );
			var fromCenter = candidate.WithZ( 0f ) - zcFlat;
			float safeLim = gm.ZoneRadius * 0.85f;
			if ( fromCenter.Length > safeLim && fromCenter.LengthSquared > 1f )
			{
				var clamped = zcFlat + fromCenter.Normal * safeLim;
				candidate = new Vector3( clamped.x, clamped.y, candidate.z );
			}
		}

		if ( IsNavMeshReady() )
		{
			try
			{
				var navPt = Scene.NavMesh.GetRandomPoint( candidate, snapRadius );
				if ( navPt.HasValue )
				{
					if ( !checkDmZone || navPt.Value.WithZ( 0f ).Distance( gm.ZoneCenter.WithZ( 0f ) ) <= gm.ZoneRadius * 0.90f )
						return navPt.Value;
				}
			}
			catch { }
		}

		return candidate;
	}

	private bool TryPickEnemySpawnTarget( ZPlayer ply, ZGameModeId mode, ZGameManager gm, out Vector3 target )
	{
		target = Vector3.Zero;
		EnsureMapCaches( Scene );

		var myPos = ply.WorldPosition;
		bool checkDmZone = mode == ZGameModeId.DM && gm is not null && gm.ZoneRadius > 60f;
		var zcFlat = checkDmZone ? gm.ZoneCenter.WithZ( 0f ) : Vector3.Zero;

		// Team modes: head toward the opposing team's spawn area first
		bool isTeamSpawnMode = mode is ZGameModeId.TDM or ZGameModeId.GangWars or ZGameModeId.Riot or ZGameModeId.HL2DM or ZGameModeId.CrisisResponse;
		if ( isTeamSpawnMode && _cachedSpawns.Count > 0 )
		{
			(ZSpawnKind primaryKind, ZSpawnKind fallbackKind) = mode switch
			{
				ZGameModeId.Riot => ply.Team == ZTeam.Police ? (ZSpawnKind.RiotRioter, ZSpawnKind.TeamA) : (ZSpawnKind.RiotLaw, ZSpawnKind.TeamB),
				ZGameModeId.GangWars => ply.Team == ZTeam.Bloodz ? (ZSpawnKind.GangGroove, ZSpawnKind.TeamB) : (ZSpawnKind.GangBloodz, ZSpawnKind.TeamA),
				ZGameModeId.HL2DM => ply.Team == ZTeam.Rebel ? (ZSpawnKind.Hl2Combine, ZSpawnKind.TeamB) : (ZSpawnKind.Hl2Rebel, ZSpawnKind.TeamA),
				ZGameModeId.CrisisResponse => ply.Team == ZTeam.Police ? (ZSpawnKind.CrisisSuspect, ZSpawnKind.TeamA) : (ZSpawnKind.CrisisSwat, ZSpawnKind.TeamB),
				_ => ply.Team == ZTeam.Terrorist ? (ZSpawnKind.TeamB, ZSpawnKind.Police) : (ZSpawnKind.TeamA, ZSpawnKind.TeamA)
			};

			ZSpawnPoint pick = null;
			int count = 0;
			for ( int pass = 0; pass < 2 && !pick.IsValid(); pass++ )
			{
				var wantKind = pass == 0 ? primaryKind : fallbackKind;
				if ( pass == 1 && fallbackKind == primaryKind ) break;
				for ( int i = 0; i < _cachedSpawns.Count; i++ )
				{
					var s = _cachedSpawns[i];
					if ( !s.IsValid() || !s.Active || s.Kind != wantKind ) continue;
					if ( s.WorldPosition.DistanceSquared( myPos ) <= 220f * 220f ) continue;
					count++;
					if ( Game.Random.Int( 0, count - 1 ) == 0 ) pick = s;
				}
			}

			if ( pick.IsValid() )
			{
				float ang = Game.Random.Float( 0f, MathF.PI * 2f );
				float rad = Game.Random.Float( 80f, 160f );
				var raw = pick.WorldPosition + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 0f );
				target = ClampAndSnapOpeningTarget( raw, checkDmZone, gm, 110f );
				return true;
			}
		}

		// DM / FFA (or fallback when team map lacks TeamA/TeamB spawns): latch onto one of the 2 nearest enemies' spawn areas ONCE
		float maxEnemyZoneDist = checkDmZone ? gm.ZoneRadius * 0.95f : float.MaxValue;
		ZPlayer best1 = null;
		float d1 = float.MaxValue;
		ZPlayer best2 = null;
		float d2 = float.MaxValue;

		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var other = players[i];
			if ( !other.IsValid() || other == ply || !other.Organism.IsValid() || !other.Organism.Alive || other.Organism.Otrub ) continue;
			if ( !ZMath.AreEnemies( ply.Team, other.Team, ply.Role, other.Role, mode ) ) continue;
			var oPos = other.WorldPosition;
			if ( checkDmZone && oPos.WithZ( 0f ).Distance( zcFlat ) > maxEnemyZoneDist ) continue;
			float dSq = myPos.DistanceSquared( oPos );
			if ( dSq < d1 )
			{
				best2 = best1; d2 = d1;
				best1 = other; d1 = dSq;
			}
			else if ( dSq < d2 )
			{
				best2 = other; d2 = dSq;
			}
		}

		var enemyPick = (best2.IsValid() && Game.Random.Float() < 0.35f) ? best2 : best1;
		if ( enemyPick.IsValid() )
		{
			var basePos = enemyPick.WorldPosition;
			float nearestSpSq = 340f * 340f;
			for ( int i = 0; i < _cachedSpawns.Count; i++ )
			{
				var s = _cachedSpawns[i];
				if ( !s.IsValid() || !s.Active || s.Kind is not (ZSpawnKind.Player or ZSpawnKind.TeamA or ZSpawnKind.TeamB) ) continue;
				float dSq = s.WorldPosition.DistanceSquared( enemyPick.WorldPosition );
				if ( dSq < nearestSpSq )
				{
					nearestSpSq = dSq;
					basePos = s.WorldPosition;
				}
			}
			float ang = Game.Random.Float( 0f, MathF.PI * 2f );
			float rad = Game.Random.Float( 90f, 150f );
			var raw = basePos + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 0f );
			target = ClampAndSnapOpeningTarget( raw, checkDmZone, gm, 110f );
			return true;
		}

		// Final fallback if no alive enemy exists yet: pick any distant player spawn point
		ZSpawnPoint anyPick = null;
		int anyCount = 0;
		for ( int i = 0; i < _cachedSpawns.Count; i++ )
		{
			var s = _cachedSpawns[i];
			if ( !s.IsValid() || !s.Active || s.Kind is not (ZSpawnKind.Player or ZSpawnKind.TeamA or ZSpawnKind.TeamB) ) continue;
			if ( s.WorldPosition.DistanceSquared( _spawnPos ) <= 300f * 300f ) continue;
			if ( checkDmZone && s.WorldPosition.WithZ( 0f ).Distance( zcFlat ) > gm.ZoneRadius * 0.90f ) continue;
			anyCount++;
			if ( Game.Random.Int( 0, anyCount - 1 ) == 0 ) anyPick = s;
		}

		if ( anyPick.IsValid() )
		{
			float ang = Game.Random.Float( 0f, MathF.PI * 2f );
			float rad = Game.Random.Float( 80f, 140f );
			var raw = anyPick.WorldPosition + new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 0f );
			target = ClampAndSnapOpeningTarget( raw, checkDmZone, gm, 110f );
			return true;
		}

		return false;
	}

	private static float GetDetectionRange( ZPlayer ply )
	{
		float best = 1500f;
		var inv = ply.Inventory;
		if ( !inv.IsValid() ) return best;

		for ( int i = 0; i < inv.Items.Count; i++ )
		{
			var d = ZWeaponDatabase.Get( inv.Items[i].WeaponId );
			if ( d is not { IsFirearm: true } ) continue;
			float r = d.Category switch
			{
				ZWeaponCategory.Sniper => 2800f,
				ZWeaponCategory.Rifle or ZWeaponCategory.Carbine or ZWeaponCategory.LMG or ZWeaponCategory.Launcher => 2400f,
				ZWeaponCategory.SMG or ZWeaponCategory.Pistol or ZWeaponCategory.Revolver => 2000f,
				ZWeaponCategory.Shotgun => 1750f,
				_ => 1800f
			};
			if ( r > best ) best = r;
		}
		return best;
	}

	private static void GetFirearmEngagementRanges( ZWeaponDef def, out float minIdeal, out float maxIdeal, out float maxFire, out float adsMin )
	{
		switch ( def?.Category )
		{
			case ZWeaponCategory.Sniper:
				minIdeal = 300f; maxIdeal = 1800f; maxFire = 2800f; adsMin = 120f; break;
			case ZWeaponCategory.Rifle:
			case ZWeaponCategory.Carbine:
			case ZWeaponCategory.LMG:
				minIdeal = 200f; maxIdeal = 1250f; maxFire = 2400f; adsMin = 140f; break;
			case ZWeaponCategory.Launcher:
				minIdeal = 320f; maxIdeal = 1100f; maxFire = 2000f; adsMin = 180f; break;
			case ZWeaponCategory.SMG:
				minIdeal = 150f; maxIdeal = 780f; maxFire = 1750f; adsMin = 140f; break;
			case ZWeaponCategory.Pistol:
			case ZWeaponCategory.Revolver:
				minIdeal = 150f; maxIdeal = 720f; maxFire = 1650f; adsMin = 130f; break;
			case ZWeaponCategory.Shotgun:
				minIdeal = 95f; maxIdeal = 420f; maxFire = 950f; adsMin = 130f; break;
			default:
				minIdeal = 180f; maxIdeal = 900f; maxFire = 1800f; adsMin = 140f; break;
		}
	}

	private ZPlayer FindBestEnemy( ZPlayer ply, ZGameModeId mode, ZGameManager gm )
	{
		// In Sandbox: peaceful by default unless zb_sandbox_combat is enabled or this bot was attacked
		bool sandboxSelfDefenseOnly = mode == ZGameModeId.Sandbox && !SandboxCombat;
		if ( sandboxSelfDefenseOnly && !_provokedBy.IsValid() ) return null;

		var eye = ply.GetEyeTransform().Position;
		ZPlayer best = null;
		float detectRange = GetDetectionRange( ply );
		float bestDistSq = 3000f * 3000f;

		var players = ZPlayer.GetAllInScene( Scene );
		float now = Time.Now;
		float elapsed = now - (gm?.RoundStartTime ?? now);

		for ( int i = 0; i < players.Count; i++ )
		{
			var other = players[i];
			if ( !other.IsValid() || other == ply || !other.Organism.IsValid()
				|| !other.Organism.Alive || other.Organism.Otrub || other.Organism.Handcuffed )
				continue;

			bool provoked = _provokedBy == other;
			bool hostile;

			if ( mode == ZGameModeId.Sandbox )
			{
				hostile = SandboxCombat || provoked;
			}
			else
			{
				hostile = ZMath.AreEnemies( ply.Team, other.Team, ply.Role, other.Role, mode );

				// Homicide / HomicideFear social deduction rules
				if ( mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear && ply.Role is not (ZRole.Traitor or ZRole.Stalker) )
				{
					if ( provoked )
					{
						hostile = true;
					}
					else
					{
						// Law enforcement & innocents never fire on police/SWAT/NG teammates
						if ( other.Team == ZTeam.Police ) continue;
						bool visiblyArmed = other.Inventory?.ActiveDef is { IsFirearm: true } or { Category: ZWeaponCategory.Melee };
						bool isActualThreat = other.Role is ZRole.Traitor or ZRole.Stalker;
						bool recentlyAttacked = other.PlayerData.IsValid() && now - other.PlayerData.LastAttackedAt < 18f;
						bool suspiciousGuilt = other.PlayerData.IsValid() && other.PlayerData.Guilt > 5f;
						if ( !(visiblyArmed && isActualThreat) && !(recentlyAttacked && (isActualThreat || suspiciousGuilt)) )
							continue;
						hostile = true;
					}
				}

				// Unified Homicide / HomicideFear traitor stealth phase (0-45s unless provoked):
				// close-range only in FindBestEnemy so TryTraitorAmbush handles bare-handed approach from afar!
				if ( mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear && ply.Role == ZRole.Traitor && hostile && !provoked )
				{
					if ( elapsed < 10f ) continue;
					if ( elapsed < 45f )
					{
						bool hasGun = HasAnyFirearm( ply.Inventory );
						float stealthDist = hasGun ? 240f : 115f;
						if ( eye.DistanceSquared( other.GetEyeTransform().Position ) > stealthDist * stealthDist ) continue;
						int witnesses = 0;
						var otherPos = other.WorldPosition;
						for ( int j = 0; j < players.Count; j++ )
						{
							var w = players[j];
							if ( !w.IsValid() || w == ply || w == other || w.Role == ZRole.Traitor ) continue;
							if ( !w.Organism.IsValid() || !w.Organism.Alive || w.Organism.Otrub || w.Organism.Handcuffed ) continue;
							if ( w.WorldPosition.DistanceSquared( otherPos ) < 360f * 360f )
							{
								witnesses++;
								if ( witnesses > 1 ) break;
							}
						}
						if ( witnesses > 1 ) continue;
					}
				}
			}

			if ( !hostile ) continue;
			float maxRange = provoked ? MathF.Max( detectRange, 3000f ) : detectRange;
			var otherEye = other.GetEyeTransform().Position;
			float dSq = eye.DistanceSquared( otherEye );
			if ( dSq > maxRange * maxRange || dSq >= bestDistSq ) continue;

			if ( !HasTargetLineOfSight( ply, eye, other ) ) continue;

			bestDistSq = dSq;
			best = other;
		}
		return best;
	}

	private bool HasTargetLineOfSight( ZPlayer ply, Vector3 eye, ZPlayer target )
	{
		var chest = (target.Fake?.IsFaked == true)
			? (target.Fake.GetPelvisPosition() + Vector3.Up * 6f)
			: (target.GetEyeTransform().Position - Vector3.Up * 11f);
		if ( HasLineOfSight( ply, eye, chest, eye.Distance( chest ) ) ) return true;

		var head = target.GetEyeTransform().Position - Vector3.Up * 2f;
		return HasLineOfSight( ply, eye, head, eye.Distance( head ) );
	}

	private bool HasLineOfSight( ZPlayer ply, Vector3 from, Vector3 to, float dist )
	{
		if ( dist < 14f ) return true;
		var tr = Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( ply.GameObject )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		// Strict 8 HU margin stops bots from shooting straight through thin walls, crates, containers & doorframes
		return !tr.Hit || tr.Distance >= dist - 8f;
	}

	private bool HasWallAhead( ZPlayer ply, Vector3 from, Vector3 dir, float dist )
	{
		if ( dist <= 4f || dir.LengthSquared < 0.01f ) return false;
		var tr = Scene.Trace.Ray( from, from + dir.Normal * dist )
			.IgnoreGameObjectHierarchy( ply.GameObject )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		return tr.Hit;
	}

	private bool IsKnownHostileForFireCheck( ZPlayer ply, ZPlayer other, ZGameModeId mode )
	{
		if ( other == _provokedBy ) return true;
		if ( mode == ZGameModeId.Sandbox ) return SandboxCombat;
		if ( mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear )
		{
			if ( ply.Role is ZRole.Traitor or ZRole.Stalker )
				return other.Role != ply.Role;
			return other.Role is ZRole.Traitor or ZRole.Stalker;
		}
		return ZMath.AreEnemies( ply.Team, other.Team, ply.Role, other.Role, mode );
	}

	private bool HasFriendlyInLineOfFire( ZPlayer ply, Vector3 eyePos, Vector3 aimPoint, ZPlayer enemy, ZGameModeId mode )
	{
		var seg = aimPoint - eyePos;
		float segLen = seg.Length;
		if ( segLen < 28f ) return false;
		var segDir = seg / segLen;

		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var other = players[i];
			if ( !other.IsValid() || other == ply || other == enemy ) continue;
			if ( !other.Organism.IsValid() || !other.Organism.Alive ) continue;
			if ( IsKnownHostileForFireCheck( ply, other, mode ) ) continue;

			var otherCenter = (other.Fake?.IsFaked == true)
				? (other.Fake.GetPelvisPosition() + Vector3.Up * 6f)
				: (other.WorldPosition + Vector3.Up * (other.IsCrouching ? 24f : 42f));
			var toOther = otherCenter - eyePos;
			float along = Vector3.Dot( toOther, segDir );
			if ( along < 10f || along > segLen - 12f ) continue;
			float perpSq = (toOther - segDir * along).LengthSquared;
			if ( perpSq < 20f * 20f ) return true;
		}
		return false;
	}

	private bool SelectBestWeapon( ZPlayer ply, float dist, ZGameModeId mode )
	{
		var inv = ply.Inventory;
		var org = ply.Organism;
		if ( !inv.IsValid() || !org.IsValid() ) return false;

		if ( org.Handcuffed || (org.LArmAmputated && org.RArmAmputated) )
		{
			if ( inv.ActiveIndex != 0 ) inv.SelectIndex( 0 );
			return false;
		}

		// Zombies / Infected prefer melee/claws
		bool meleeSpecialist = ply.Role is ZRole.Zombie or ZRole.Infected or ZRole.Stalker;
		if ( !meleeSpecialist )
		{
			int curIdx = inv.ActiveIndex;
			var curDef = inv.ActiveDef;
			var curItem = inv.ActiveItem;
			bool curIsFirearm = curDef is { IsFirearm: true } && curItem is not null;
			bool curReloading = ply.Weapons.IsValid() && (ply.Weapons.IsReloading || ply.Weapons.ShootgunReloadUntil > Time.Now);
			bool curHasRound = curIsFirearm && (curItem.Clip > 0 || curItem.Chambered);
			bool curUnsafeLauncher = curIsFirearm
				&& (curDef.Category == ZWeaponCategory.Launcher || string.Equals( curDef.Id, "weapon_ags_30_handheld", StringComparison.OrdinalIgnoreCase ))
				&& dist < 240f;

			int bestGun = -1;
			int bestScore = -1;
			for ( int i = 0; i < inv.Items.Count; i++ )
			{
				var it = inv.Items[i];
				var d = ZWeaponDatabase.Get( it.WeaponId );
				if ( d is not { IsFirearm: true } ) continue;
				if ( org.RArmAmputated && d.TwoHanded ) continue;
				if ( (d.Category == ZWeaponCategory.Launcher || string.Equals( d.Id, "weapon_ags_30_handheld", StringComparison.OrdinalIgnoreCase )) && dist < 240f ) continue; // never point-blank RPG/AGS self
				bool hasAmmo = it.Clip > 0 || it.Chambered || inv.GetAmmo( d.AmmoType ) > 0;
				if ( !hasAmmo ) continue;

				int score = d.Category switch
				{
					ZWeaponCategory.Rifle or ZWeaponCategory.Carbine or ZWeaponCategory.LMG => 60,
					ZWeaponCategory.SMG => 55,
					ZWeaponCategory.Shotgun => dist < 380f ? 65 : 35,
					ZWeaponCategory.Sniper => dist > 300f ? 62 : 30,
					ZWeaponCategory.Pistol or ZWeaponCategory.Revolver => 40,
					ZWeaponCategory.Launcher => 25,
					_ => 30
				};
				if ( it.Clip > 0 || it.Chambered ) score += 15;
				if ( i == curIdx && (curHasRound || curReloading) ) score += 14;
				if ( score > bestScore ) { bestScore = score; bestGun = i; }
			}
			if ( bestGun >= 0 )
			{
				if ( bestGun != curIdx )
				{
					if ( curIsFirearm && !curUnsafeLauncher && (curHasRound || curReloading) && Time.Now < _nextWeaponSwitchAt )
						return true;
					inv.SelectIndex( bestGun );
					_nextWeaponSwitchAt = Time.Now + 1.6f;
				}
				return true;
			}
		}

		int meleeIdx = -1;
		for ( int i = 0; i < inv.Items.Count; i++ )
		{
			var d = ZWeaponDatabase.Get( inv.Items[i].WeaponId );
			if ( d?.Category == ZWeaponCategory.Melee && !((org.LArmAmputated || org.RArmAmputated) && d.TwoHanded) )
			{
				meleeIdx = i;
				break;
			}
		}
		if ( meleeIdx >= 0 )
		{
			if ( inv.ActiveIndex != meleeIdx ) inv.SelectIndex( meleeIdx );
			return true;
		}

		if ( inv.ActiveIndex != 0 ) inv.SelectIndex( 0 );
		// Only raise fists inside 95 HU (or Zombie/Furry) so sprinting doesn't flicker FistsRaised 4x/s!
		if ( ply.Weapons.IsValid() && (dist <= 95f || ply.PlayerClass is ZPlayerClassId.HeadcrabZombie or ZPlayerClassId.Furry) )
			ply.Weapons.FistsRaised = true;
		return mode is ZGameModeId.Superfighters or ZGameModeId.ScugArena || ply.PlayerClass is ZPlayerClassId.HeadcrabZombie or ZPlayerClassId.Furry;
	}

	private void ExecuteSteeringAndCombat( ZPlayer ply )
	{
		if ( !ply.Controller.IsValid() || !ply.Inventory.IsValid() || !ply.Weapons.IsValid() ) return;

		var pos = ply.WorldPosition;

		// Pause steering/WishVelocity during hit-stagger so melee/fist knockback visibly shoves the bot back
		if ( Time.Now < _hitStaggerUntil )
		{
			ply.Controller.WishVelocity = Vector3.Zero;
			ply.NetInputMove = Vector3.Zero;
			ply.NetInputAttack1 = false;
			ply.NetInputAttack2 = false;
			ply.NetInputRun = false;
			_burstFireUntil = 0f;
			_meleeBlockUntil = 0f;
			_smoothedMoveDir = Vector3.Zero;
			bool keepCrouch = NeedsLowCeilingCrouch( ply );
			ply.NetInputDuck = keepCrouch;
			ply.Controller.UpdateDucking( keepCrouch );
			_stuckCheckPos = pos;
			return;
		}

		bool reloading = ply.Weapons.IsReloading || ply.Weapons.ShootgunReloadUntil > Time.Now;

		// Validate current enemy between Think ticks
		bool validEnemy = State == ZBotState.Combat
			&& _enemy.IsValid()
			&& _enemy.Organism.IsValid()
			&& _enemy.Organism.Alive
			&& !_enemy.Organism.Otrub;
		if ( State == ZBotState.Combat && !validEnemy )
		{
			_enemy = null;
			_combatClosing = false;
			_meleeClosing = false;
			if ( !_lastCombatEnemy.IsValid() || !_lastCombatEnemy.Organism.IsValid() || !_lastCombatEnemy.Organism.Alive || _lastCombatEnemy.Organism.Otrub )
				_lastCombatEnemy = null;
			State = ZBotState.Patrol;
		}

		// 1. Resolve movement target via NavMesh (with automatic direct fallback if NavMesh unavailable)
		bool activeDefuse = false;
		if ( State == ZBotState.DefuseBomb )
		{
			var bomb = ZBombEntity.FindActiveInScene( Scene );
			if ( bomb.IsValid() && bomb.IsPlanted && pos.DistanceSquared( bomb.WorldPosition ) <= 68f * 68f )
			{
				activeDefuse = bomb.BotDefuseStep( ply, Math.Clamp( Time.Delta, 0f, 0.05f ) );
				var toBomb = (bomb.WorldPosition - pos);
				if ( toBomb.LengthSquared > 1f )
					_desiredEyeAngles = SanitizeAngles( Rotation.LookAt( toBomb.Normal, Vector3.Up ).Angles() );
			}
		}
		else if ( State == ZBotState.PlantBomb )
		{
			var bomb = ZBombEntity.FindActiveInScene( Scene );
			if ( bomb.IsValid() && !bomb.IsPlanted && bomb.BotCarrier == ply )
				bomb.BotCarryStep( ply );
		}

		Vector3 steerTarget = _moveTarget;
		if ( State is not (ZBotState.Heal or ZBotState.Idle) && !activeDefuse && _moveTarget != Vector3.Zero )
		{
			UpdateNavPath( pos, _moveTarget );
			if ( _pathPoints.Count > 0 && _pathIndex < _pathPoints.Count )
			{
				while ( _pathIndex < _pathPoints.Count - 1 )
				{
					var wp = _pathPoints[_pathIndex];
					if ( pos.WithZ( 0f ).Distance( wp.WithZ( 0f ) ) < 30f && MathF.Abs( pos.z - wp.z ) < 68f )
						_pathIndex++;
					else
						break;
				}
				steerTarget = _pathPoints[_pathIndex];
			}
		}

		var toTarget = (steerTarget - pos).WithZ( 0f );
		float distToSteer = toTarget.Length;
		var rawMoveDir = (State is not (ZBotState.Heal or ZBotState.Idle) && !activeDefuse && distToSteer > 10f) ? (toTarget / distToSteer) : Vector3.Zero;

		// 2. Combat aiming, strafing, crouch, firearm safety & melee/block logic (obstacle avoidance runs AFTER!)
		float enemyDist = float.MaxValue;
		bool holdingFirearm = ply.Inventory.ActiveDef is { IsFirearm: true };
		bool enemyLow = false;
		var mode = ZGameManager.Current?.ModeId ?? ZGameModeId.Homicide;

		if ( validEnemy )
		{
			var enemyPos = GetPlayerCenter( _enemy );
			enemyDist = pos.Distance( enemyPos );
			enemyLow = _enemy.Fake?.IsFaked == true || _enemy.IsCrouching;

			// Smooth organic aim offset & human acquisition error (tighter angular sway at longer range so aligned stays reachable!)
			float effSkill = GetEffectiveSkill();
			_acqError = Angles.Lerp( _acqError, Angles.Zero, Math.Clamp( Time.Delta * (3.2f + effSkill * 1.6f), 0f, 1f ) );
			if ( Time.Now >= _nextAimDrift )
			{
				_nextAimDrift = Time.Now + Game.Random.Float( 0.45f, 0.95f );
				float painSpread = Math.Clamp( ply.Organism.Pain / 65f, 0f, 1.2f );
				float fearSpread = Math.Clamp( ply.Organism.FearAdd * 1.1f, 0f, 0.9f );
				float distScale = Math.Clamp( 340f / MathF.Max( enemyDist, 140f ), 0.28f, 1.05f );
				float mag = Math.Clamp( (1.15f + painSpread * 0.95f + fearSpread * 0.75f) * distScale / effSkill, 0.28f, 3.4f );
				_aimOffsetTarget = new Angles( Game.Random.Float( -mag * 0.75f, mag * 0.75f ), Game.Random.Float( -mag, mag ), 0f );
			}
			_aimOffset = Angles.Lerp( _aimOffset, _aimOffsetTarget, Math.Clamp( Time.Delta * 5f, 0f, 1f ) );

			var eyePos = ply.GetEyeTransform().Position;
			var chestPoint = (_enemy.Fake?.IsFaked == true)
				? (_enemy.Fake.GetPelvisPosition() + Vector3.Up * 6f)
				: (_enemy.GetEyeTransform().Position - Vector3.Up * 11f);
			var headPt = _enemy.Fake?.IsFaked == true ? chestPoint : (_enemy.GetEyeTransform().Position - Vector3.Up * 2f);

			bool runCombatTraces = Time.Now >= _nextCombatTraceAt || _cachedLosEnemy != _enemy;
			if ( runCombatTraces )
			{
				_nextCombatTraceAt = Time.Now + 0.13f;
				_cachedLosEnemy = _enemy;
				float chestDist = eyePos.Distance( chestPoint );
				bool chestLos = HasLineOfSight( ply, eyePos, chestPoint, chestDist );
				if ( chestLos )
				{
					_cachedAimLos = true;
					_cachedAimHead = false;
				}
				else if ( _enemy.Fake?.IsFaked != true )
				{
					float headDist = eyePos.Distance( headPt );
					bool headLos = HasLineOfSight( ply, eyePos, headPt, headDist );
					_cachedAimLos = headLos;
					_cachedAimHead = headLos;
				}
				else
				{
					_cachedAimLos = false;
					_cachedAimHead = false;
				}
			}

			var aimPoint = _cachedAimHead ? headPt : chestPoint;
			float eyeToAimDist = eyePos.Distance( aimPoint );
			bool hasAimLos = _cachedAimLos;

			var toAim = aimPoint - eyePos;
			var aimDir = toAim.LengthSquared > 1f ? toAim.Normal : ply.SyncedEyeAngles.ToRotation().Forward;
			var rawAimAng = toAim.LengthSquared > 1f
				? SanitizeAngles( Rotation.LookAt( aimDir, Vector3.Up ).Angles() )
				: _desiredEyeAngles;
			_desiredEyeAngles = SanitizeAngles( rawAimAng + _aimOffset + _acqError );

			var curDef = ply.Inventory.ActiveDef;
			var curItem = ply.Inventory.ActiveItem;

			if ( holdingFirearm && curItem is not null )
			{
				_meleeBlockUntil = 0f;
				_meleeClosing = false;
				GetFirearmEngagementRanges( curDef, out float minIdealDist, out float maxIdealDist, out float maxFireDist, out float adsMinDist );

				// Strafe perpendicular to enemy (probe walls < 34 HU so bots flip away instead of rubbing brick corners!)
				if ( Time.Now >= _nextStrafeFlip )
				{
					_nextStrafeFlip = Time.Now + Game.Random.Float( 1.2f, 2.6f );
					_strafeDir = -_strafeDir;
					if ( enemyDist > 280f && !reloading && Game.Random.Float() < 0.3f )
						_tacticalCrouchUntil = Time.Now + Game.Random.Float( 1.4f, 2.8f );
					if ( enemyDist > 380f && !reloading && Game.Random.Float() < 0.35f )
						_holdFirePauseUntil = Time.Now + Game.Random.Float( 0.6f, 1.1f );
				}

				var toEnemyFlat = (enemyPos - pos).WithZ( 0f );
				var enemyFwd = toEnemyFlat.LengthSquared > 1f
					? toEnemyFlat.Normal
					: ply.SyncedEyeAngles.ToRotation().Forward.WithZ( 0f ).Normal;
				var strafeRight = Vector3.Cross( enemyFwd, Vector3.Up );
				if ( strafeRight.LengthSquared > 0.01f ) strafeRight = strafeRight.Normal;

				if ( runCombatTraces )
				{
					var waistPos = pos + Vector3.Up * 36f;
					if ( HasWallAhead( ply, waistPos, strafeRight * _strafeDir, 34f ) )
					{
						_strafeDir = -_strafeDir;
						_nextStrafeFlip = Time.Now + Game.Random.Float( 1.2f, 2.4f );
					}
					_cachedWallBehind = HasWallAhead( ply, waistPos, -enemyFwd, 32f );
				}
				bool wallBehind = _cachedWallBehind;

				// Hysteretic commitment between sprinting to close distance vs standing/strafing to attack
				if ( reloading )
				{
					_combatClosing = false;
				}
				else if ( _combatClosing && enemyDist <= maxFireDist * 0.72f )
				{
					_combatClosing = false;
					_combatPostureLockUntil = Time.Now + 1.6f;
				}
				else if ( Time.Now >= _combatPostureLockUntil )
				{
					if ( !_combatClosing && enemyDist > maxFireDist + 40f )
					{
						_combatClosing = true;
						_combatPostureLockUntil = Time.Now + 1.6f;
					}
					else if ( _combatClosing && enemyDist <= maxFireDist - 180f )
					{
						_combatClosing = false;
						_combatPostureLockUntil = Time.Now + 1.6f;
					}
				}

				if ( reloading )
				{
					// Back off slightly while reloading (or strafe laterally if backed against a wall)
					rawMoveDir = wallBehind
						? (strafeRight * _strafeDir)
						: (-enemyFwd * 0.65f + strafeRight * _strafeDir * 0.55f);
					if ( rawMoveDir.LengthSquared > 0.01f ) rawMoveDir = rawMoveDir.Normal;
					ply.NetInputAttack1 = false;
					ply.NetInputAttack2 = false;
					ply.NetInputRun = false;
					if ( ply.IsSprintingInput ) ply.IsSprintingInput = false;
					_burstFireUntil = 0f;
				}
				else if ( _combatClosing )
				{
					// Out of weapon effective range (e.g. shotgun afar): commit to sprinting closer without ADS stutter
					ply.NetInputAttack1 = false;
					ply.NetInputAttack2 = false;
					_burstFireUntil = 0f;
				}
				else
				{
					// Committed to Attack posture: clear sprint BEFORE firing so IsWeaponSprinting never drops the shot!
					ply.NetInputRun = false;
					if ( ply.IsSprintingInput ) ply.IsSprintingInput = false;

					if ( enemyDist < minIdealDist )
						rawMoveDir = wallBehind
							? (strafeRight * _strafeDir)
							: (-enemyFwd * 0.35f + strafeRight * _strafeDir * 0.85f).Normal;
					else if ( enemyDist <= maxIdealDist )
						rawMoveDir = (Time.Now < _tacticalCrouchUntil || Time.Now < _holdFirePauseUntil)
							? Vector3.Zero
							: (strafeRight * _strafeDir * 0.65f);
					else if ( rawMoveDir.LengthSquared > 0.01f )
						rawMoveDir = (rawMoveDir * 0.45f + strafeRight * _strafeDir * 0.55f).Normal;
					else
						rawMoveDir = strafeRight * _strafeDir * 0.6f;

					bool wantAds = enemyDist >= adsMinDist || ZConVars.AimToShoot > 0;
					ply.NetInputAttack2 = wantAds;

					// Tactical corner/cover leaning during ranged gunfights
					if ( runCombatTraces && enemyDist > 160f && enemyDist < 1400f && !ply.NetInputRun )
					{
						var eyeRight = ply.SyncedEyeAngles.ToRotation().Right.WithZ( 0f );
						if ( eyeRight.LengthSquared > 0.01f ) eyeRight = eyeRight.Normal;
						bool blockL = HasWallAhead( ply, eyePos, eyeRight * -1f, 24f );
						bool blockR = HasWallAhead( ply, eyePos, eyeRight, 24f );
						if ( blockL && !blockR ) { _tacticalLean = 0.85f; _tacticalLeanUntil = Time.Now + Game.Random.Float( 1.5f, 3.0f ); }
						else if ( blockR && !blockL ) { _tacticalLean = -0.85f; _tacticalLeanUntil = Time.Now + Game.Random.Float( 1.5f, 3.0f ); }
						else if ( Time.Now >= _tacticalLeanUntil ) _tacticalLean = 0f;
					}
					else if ( Time.Now >= _tacticalLeanUntil )
					{
						_tacticalLean = 0f;
					}

					// Verify aim alignment against both desired (with organic sway) and true target angle
					float desYawErr = MathF.Abs( ZMath.AngleDifference( _desiredEyeAngles.yaw, ply.SyncedEyeAngles.yaw ) );
					float desPitchErr = MathF.Abs( ZMath.AngleDifference( _desiredEyeAngles.pitch, ply.SyncedEyeAngles.pitch ) );
					float rawYawErr = MathF.Abs( ZMath.AngleDifference( rawAimAng.yaw, ply.SyncedEyeAngles.yaw ) );
					float rawPitchErr = MathF.Abs( ZMath.AngleDifference( rawAimAng.pitch, ply.SyncedEyeAngles.pitch ) );
					float maxAimErr = enemyDist < 160f ? 14f : (enemyDist < 600f ? 9.5f : 7.5f);
					bool aligned = desYawErr < maxAimErr && desPitchErr < maxAimErr
						&& rawYawErr < maxAimErr + 4.5f && rawPitchErr < maxAimErr + 4.5f;
					bool hasRound = curItem.Clip > 0 || curItem.Chambered;
					bool isExplosiveLauncher = curDef.Category == ZWeaponCategory.Launcher
						|| string.Equals( curDef.Id, "weapon_ags_30_handheld", StringComparison.OrdinalIgnoreCase );
					if ( runCombatTraces )
					{
						_cachedLauncherUnsafe = isExplosiveLauncher
							&& (enemyDist < 220f || HasWallAhead( ply, eyePos, aimDir, 180f ));
					}
					bool launcherUnsafe = isExplosiveLauncher && (enemyDist < 220f || _cachedLauncherUnsafe);

					if ( !hasRound )
					{
						ply.NetInputAttack1 = false;
						ply.NetInputAttack2 = false;
						ply.NetInputRun = false;
						if ( ply.IsSprintingInput ) ply.IsSprintingInput = false;
						_burstFireUntil = 0f;
						if ( ply.Inventory.GetAmmo( curDef.AmmoType ) > 0 )
							ply.Weapons.HostReloadOrCycle();
						else
							SelectBestWeapon( ply, enemyDist, mode );
					}
					else if ( launcherUnsafe )
					{
						// Never fire RPG / AGS-30 point-blank or into a close wall; switch weapon or back off!
						ply.NetInputAttack1 = false;
						ply.NetInputAttack2 = false;
						_burstFireUntil = 0f;
						SelectBestWeapon( ply, enemyDist, mode );
						if ( !wallBehind )
							rawMoveDir = (-enemyFwd * 0.75f + strafeRight * _strafeDir * 0.65f).Normal;
					}
					else if ( curItem.Clip > 0 && !curItem.Chambered && curDef.SupportsChamber && (curDef.BoltAction || (ZWeaponExactData.TryGet( curDef.Id, out var cycEx ) && !cycEx.AutomaticDraw)) )
					{
						ply.NetInputAttack1 = false;
						ply.NetInputAttack2 = false;
						ply.NetInputRun = false;
						if ( ply.IsSprintingInput ) ply.IsSprintingInput = false;
						_burstFireUntil = 0f;
						ply.Weapons.HostReloadOrCycle();
					}
					else
					{
						bool weaponReady = Time.Now >= ply.Weapons.DeployUntil && ply.Weapons.LerpCloseAnim <= 0.35f;
						bool aimToShootReady = ZConVars.AimToShoot <= 0 || ply.IsAiming;
						if ( runCombatTraces )
						{
							var curEyeFwd = ply.SyncedEyeAngles.ToRotation().Forward;
							float muzzleProbeDist = MathF.Min( 28f, MathF.Max( 8f, eyeToAimDist - 10f ) );
							_cachedMuzzleBlocked = HasWallAhead( ply, eyePos, curEyeFwd, muzzleProbeDist );
							_cachedFriendlyInWay = hasAimLos && HasFriendlyInLineOfFire( ply, eyePos, aimPoint, _enemy, mode );
						}
						bool muzzleBlocked = _cachedMuzzleBlocked;
						bool friendlyInWay = hasAimLos && _cachedFriendlyInWay;

						if ( friendlyInWay || muzzleBlocked || ply.Weapons.LerpCloseAnim > 0.35f )
						{
							// Step laterally to clear doorframe or friendly line of fire
							rawMoveDir = strafeRight * _strafeDir;
						}

						if ( aligned && weaponReady && aimToShootReady && !muzzleBlocked && !friendlyInWay && enemyDist <= maxFireDist + 60f && Time.Now >= _combatReactionUntil && hasAimLos )
						{
							float cadenceScale = 1f / Math.Clamp( effSkill, 0.7f, 1.3f );
							if ( (curItem.FireMode == ZFireMode.Auto && enemyDist < 1150f) || curItem.FireMode == ZFireMode.Burst )
							{
								if ( Time.Now < _burstFireUntil )
								{
									ply.NetInputAttack1 = true;
								}
								else if ( Time.Now >= _nextFireBurst )
								{
									float burstLen = curItem.FireMode == ZFireMode.Burst
										? 0.24f
										: (enemyDist < 580f ? Game.Random.Float( 0.18f, 0.36f ) : Game.Random.Float( 0.10f, 0.18f ));
									float pauseLen = enemyDist < 580f
										? Game.Random.Float( 0.26f, 0.52f )
										: Game.Random.Float( 0.30f, 0.55f );
									_burstFireUntil = Time.Now + burstLen;
									_nextFireBurst = _burstFireUntil + pauseLen * cadenceScale;
									ply.NetInputAttack1 = true;
									float prevNextFire = ply.Weapons.NextFireTime;
									int prevClip = curItem.Clip;
									bool prevChambered = curItem.Chambered;
									ply.Weapons.HostPrimaryPressed();
									if ( ply.Weapons.NextFireTime <= prevNextFire && curItem.Clip == prevClip && curItem.Chambered == prevChambered )
									{
										_burstFireUntil = 0f;
										_nextFireBurst = Time.Now + 0.06f;
										ply.NetInputAttack1 = false;
									}
								}
								else
								{
									ply.NetInputAttack1 = false;
								}
							}
							else
							{
								ply.NetInputAttack1 = false;
								if ( Time.Now >= _nextFireBurst && Time.Now >= ply.Weapons.NextFireTime )
								{
									float delay = curDef.Category is ZWeaponCategory.Sniper or ZWeaponCategory.Shotgun or ZWeaponCategory.Revolver
										? Game.Random.Float( 0.42f, 0.78f )
										: Game.Random.Float( 0.20f, 0.42f );
									_nextFireBurst = Time.Now + delay * cadenceScale;
									float prevNextFire = ply.Weapons.NextFireTime;
									int prevClip = curItem.Clip;
									bool prevChambered = curItem.Chambered;
									ply.Weapons.HostPrimaryPressed();
									if ( ply.Weapons.NextFireTime <= prevNextFire && curItem.Clip == prevClip && curItem.Chambered == prevChambered )
										_nextFireBurst = Time.Now + 0.06f;
								}
							}
						}
						else
						{
							ply.NetInputAttack1 = false;
							_burstFireUntil = 0f;
						}
					}
				}
			}
			else
			{
				// Melee / Fists combat (uses 3D eye-to-aimPoint reach + opportunistic melee blocking)
				_combatClosing = false;
				if ( enemyDist > 125f ) _meleeClosing = true;
				else if ( enemyDist < 88f ) _meleeClosing = false;
				ply.NetInputAttack1 = false;
				_burstFireUntil = 0f;
				float meleeRange = curDef?.Category == ZWeaponCategory.Melee
					? Math.Clamp( curDef.MeleeReach + 6f, 52f, 84f )
					: 48f;
				float yawErr = MathF.Abs( ZMath.AngleDifference( rawAimAng.yaw, ply.SyncedEyeAngles.yaw ) );

				// Raise fists smoothly once inside 115 HU range (zero sprint-flicker loop!)
				if ( curDef?.Category == ZWeaponCategory.Hands && !ply.Weapons.FistsRaised && enemyDist <= 115f )
				{
					ply.Weapons.FistsRaised = true;
					_nextFireBurst = MathF.Max( _nextFireBurst, Time.Now + 0.38f );
				}

				// Opportunistic melee / fists blocking when facing an incoming close-range melee threat
				if ( Time.Now < _meleeBlockUntil )
				{
					if ( ply.Weapons.IsBlocking )
					{
						ply.NetInputAttack2 = true;
					}
					else
					{
						// HostTick auto-dropped block (e.g. parried/blocked hit or stamina <= 90) -> counter-swing immediately
						_meleeBlockUntil = 0f;
						ply.NetInputAttack2 = false;
					}
				}
				else
				{
					ply.NetInputAttack2 = false;
					bool canBlock = ((curDef?.Category == ZWeaponCategory.Melee || curDef?.Id is "weapon_hg_mug" or "weapon_ram") && ply.Organism.Stamina > 105f)
						|| (curDef?.Category == ZWeaponCategory.Hands && ply.Weapons.FistsRaised && ply.PlayerClass != ZPlayerClassId.HeadcrabZombie
							&& !(ply.Organism.LArmAmputated && ply.Organism.RArmAmputated) && ply.Organism.Stamina > 105f);

					if ( canBlock && !enemyLow && !ply.Weapons.IsBlocking && eyeToAimDist <= 105f && yawErr < 40f
						&& Time.Now >= _nextMeleeBlockTry && Time.Now >= ply.Weapons.NextFireTime && Time.Now - ply.Weapons.BlockStartTime >= 1.2f
						&& _enemy.Inventory?.ActiveDef is not { IsFirearm: true } )
					{
						var enemyToBot = (pos - enemyPos).WithZ( 0f );
						bool enemyFacingBot = enemyToBot.LengthSquared > 1f
							&& Vector3.Dot( _enemy.SyncedEyeAngles.ToRotation().Forward.WithZ( 0f ).Normal, enemyToBot.Normal ) > 0.35f;
						if ( enemyFacingBot && (_enemy.NetInputAttack1 || (Time.Now < _nextFireBurst && eyeToAimDist <= 82f)) )
						{
							float blockChance = _enemy.NetInputAttack1 ? 0.45f : 0.22f;
							if ( Game.Random.Float() < blockChance )
							{
								ply.Weapons.IsBlocking = true;
								ply.Weapons.BlockStartTime = Time.Now;
								ply.NetInputAttack2 = true;
								_meleeBlockUntil = Time.Now + Game.Random.Float( 0.45f, 0.72f );
								_nextMeleeBlockTry = Time.Now + Game.Random.Float( 2.6f, 4.2f );
							}
							else
							{
								_nextMeleeBlockTry = Time.Now + 0.45f;
							}
						}
					}
				}

				// Swing only when not blocking, within true 3D eye-to-aimPoint reach, and weapon NextFireTime is clear
				if ( !ply.Weapons.IsBlocking && Time.Now >= _meleeBlockUntil
					&& eyeToAimDist <= meleeRange && yawErr < 30f
					&& Time.Now >= _nextFireBurst && Time.Now >= ply.Weapons.NextFireTime && Time.Now >= _combatReactionUntil )
				{
					float baseDelay = MathF.Max( curDef?.MeleeDelay ?? 0.52f, 0.45f );
					_nextFireBurst = Time.Now + baseDelay + Game.Random.Float( 0.06f, 0.28f );
					ply.Weapons.HostPrimaryPressed();
				}

				if ( eyeToAimDist < meleeRange * 0.65f )
					rawMoveDir = Vector3.Zero;
			}
		}
		else
		{
			_combatClosing = false;
			_meleeClosing = false;
			ply.NetInputAttack1 = false;
			_burstFireUntil = 0f;
			_meleeBlockUntil = 0f;

			if ( State == ZBotState.Chase && _holdingAngle && holdingFirearm && !reloading )
			{
				ply.NetInputAttack2 = true;
				ply.NetInputRun = false;
				if ( ply.IsSprintingInput ) ply.IsSprintingInput = false;
				var holdEye = ply.GetEyeTransform().Position;
				var holdTo = (_lastKnownEnemyPos + Vector3.Up * 36f) - holdEye;
				if ( holdTo.LengthSquared > 4f )
					_desiredEyeAngles = SanitizeAngles( Rotation.LookAt( holdTo.Normal, Vector3.Up ).Angles() );
			}
			else
			{
				ply.NetInputAttack2 = false;
				if ( State is ZBotState.Idle or ZBotState.Patrol or ZBotState.Investigate && Time.Now < _glanceUntil && _glancePos != Vector3.Zero )
				{
					var gEye = ply.GetEyeTransform().Position;
					var gTo = _glancePos - gEye;
					if ( gTo.LengthSquared > 4f )
						_desiredEyeAngles = SanitizeAngles( Rotation.LookAt( gTo.Normal, Vector3.Up ).Angles() );
				}
				else if ( _smoothedMoveDir.LengthSquared > 0.04f )
				{
					var lookDir = _smoothedMoveDir.Normal;
					float pitch = 0f;
					if ( distToSteer > 24f )
					{
						float dz = steerTarget.z - pos.z;
						pitch = Math.Clamp( -MathF.Atan2( dz, distToSteer ) * (180f / MathF.PI), -25f, 25f );
					}
					var flatYaw = Rotation.LookAt( lookDir, Vector3.Up ).Angles().yaw;
					_desiredEyeAngles = SanitizeAngles( new Angles( pitch, flatYaw, 0f ) );
				}
			}
			if ( Time.Now >= _tacticalLeanUntil )
				_tacticalLean = 0f;
		}

		// 3. Soft bot-to-bot separation (prevents doorway capsule pileups) + final obstacle/door avoidance AFTER combat strafe
		if ( State != ZBotState.Heal )
		{
			rawMoveDir = ApplyPeerSeparation( ply, pos, rawMoveDir, (!holdingFirearm && validEnemy) ? _enemy : null );
			if ( rawMoveDir.LengthSquared > 0.01f )
			{
				bool allowStepJump = !(validEnemy && holdingFirearm && ply.NetInputAttack2);
				rawMoveDir = ApplyObstacleAvoidanceAndDoors( ply, pos, rawMoveDir.Normal, allowStepJump );
			}
		}

		// 4. Smooth movement direction to prevent wall-scrape flickering in locomotion anims
		if ( rawMoveDir.LengthSquared > 0.001f )
		{
			var targetDir = rawMoveDir.Length > 1f ? rawMoveDir.Normal : rawMoveDir;
			_smoothedMoveDir = Vector3.Lerp( _smoothedMoveDir, targetDir, Math.Clamp( Time.Delta * 10f, 0f, 1f ) );
			if ( _smoothedMoveDir.LengthSquared > 1f ) _smoothedMoveDir = _smoothedMoveDir.Normal;
		}
		else
		{
			_smoothedMoveDir = Vector3.Lerp( _smoothedMoveDir, Vector3.Zero, Math.Clamp( Time.Delta * 14f, 0f, 1f ) );
			if ( _smoothedMoveDir.LengthSquared < 0.01f ) _smoothedMoveDir = Vector3.Zero;
		}

		// 5. Crouch state (sync both NetInputDuck and PlayerController.UpdateDucking; auto-crouch for low melee targets or bomb work!)
		bool unfaking = ply.Fake.IsValid() && ply.Fake.IsUnfaking;
		bool wantCrouch = unfaking
			|| State == ZBotState.Heal
			|| activeDefuse
			|| (validEnemy && Time.Now < _tacticalCrouchUntil && !reloading && holdingFirearm)
			|| (validEnemy && !holdingFirearm && enemyLow && enemyDist < 110f)
			|| NeedsLowCeilingCrouch( ply );
		ply.NetInputDuck = wantCrouch;
		ply.Controller.UpdateDucking( wantCrouch );

		// 6. Sprint & cautious walk gating
		bool openingPushSprint = State == ZBotState.Patrol
			&& !_hasSpottedEnemy
			&& _hasOpeningSpawnTarget
			&& !_openingSpawnReached
			&& pos.WithZ( 0f ).Distance( _openingSpawnTarget.WithZ( 0f ) ) > 320f;
		bool wantSprint = !wantCrouch
			&& !reloading
			&& !activeDefuse
			&& !ply.NetInputAttack2
			&& !ply.NetInputAttack1
			&& !ply.Weapons.IsBlocking
			&& ply.Organism.Stamina > 45f
			&& (_smoothedMoveDir.LengthSquared > 0.25f)
			&& (State == ZBotState.Flee
				|| (State == ZBotState.Chase && !_holdingAngle)
				|| _inZoneEscape
				|| openingPushSprint
				|| (State == ZBotState.Combat && ((!holdingFirearm && _meleeClosing) || (holdingFirearm && _combatClosing))));
		bool wantWalk = !wantCrouch && !wantSprint && !validEnemy && (
			(State == ZBotState.Chase && _holdingAngle)
			|| (State == ZBotState.Investigate && _investigateNear)
			|| State == ZBotState.Ambush
			|| (State == ZBotState.Patrol && mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear && _archetype is ZBotArchetype.Cautious or ZBotArchetype.Nervous));
		ply.NetInputRun = wantSprint;
		if ( !wantSprint && ply.IsSprintingInput ) ply.IsSprintingInput = false;
		ply.NetInputWalk = wantWalk;
		if ( wantSprint || reloading || !holdingFirearm )
			_tacticalLean = 0f;

		// 7. Sync NetInputMove in eye-yaw local space so ZPlayer.Movement.StepZCityInertia computes exact speeds & animations
		var eyeYawRot = Rotation.FromYaw( ply.SyncedEyeAngles.yaw );
		ply.NetInputMove = new Vector3(
			Vector3.Dot( _smoothedMoveDir, eyeYawRot.Forward ),
			Vector3.Dot( _smoothedMoveDir, eyeYawRot.Left ),
			0f );

		float speed = wantCrouch
			? ply.Controller.DuckedSpeed
			: (wantWalk ? MathF.Max( 52f, ply.Controller.WalkSpeed * 0.65f ) : (wantSprint ? MathF.Max( ply.Controller.RunSpeed, ply.Controller.WalkSpeed ) : ply.Controller.WalkSpeed));
		if ( !float.IsFinite( speed ) || speed < 10f ) speed = 85f;
		ply.Controller.WishVelocity = _smoothedMoveDir * speed;

		// 8. Stuck detection & recovery
		TickStuckDetection( ply, pos, rawMoveDir );
	}

	private Vector3 ApplyPeerSeparation( ZPlayer ply, Vector3 pos, Vector3 moveDir, ZPlayer excludeTarget )
	{
		if ( Time.Now >= _nextSepAt )
		{
			_nextSepAt = Time.Now + 0.10f;
			Vector3 sep = Vector3.Zero;
			const float sepRadius = 38f;
			const float sepRadiusSq = sepRadius * sepRadius;
			var players = ZPlayer.GetAllInScene( Scene );
			for ( int i = 0; i < players.Count; i++ )
			{
				var other = players[i];
				if ( !other.IsValid() || other == ply || other == excludeTarget ) continue;
				if ( !other.Organism.IsValid() || !other.Organism.Alive ) continue;
				if ( other.Fake.IsValid() && other.Fake.IsFaked ) continue;
				if ( MathF.Abs( other.WorldPosition.z - pos.z ) > 52f ) continue;

				var diff = (pos - other.WorldPosition).WithZ( 0f );
				float distSq = diff.LengthSquared;
				if ( distSq >= sepRadiusSq ) continue;
				if ( distSq < 0.25f )
				{
					sep += new Vector3( _strafeDir, 0.35f, 0f );
					continue;
				}
				float dist = MathF.Sqrt( distSq );
				float weight = (sepRadius - dist) / sepRadius;
				sep += (diff / dist) * weight;
			}
			_cachedSepVec = sep;
		}

		if ( _cachedSepVec.LengthSquared < 0.001f ) return moveDir;
		if ( moveDir.LengthSquared < 0.01f )
			return _cachedSepVec.Length > 0.32f ? _cachedSepVec.Normal * 0.65f : Vector3.Zero;

		var combined = moveDir + _cachedSepVec * 0.85f;
		return combined.LengthSquared > 0.001f ? combined.Normal : moveDir;
	}

	private Vector3 ApplyObstacleAvoidanceAndDoors( ZPlayer ply, Vector3 pos, Vector3 moveDir, bool allowJump )
	{
		if ( Time.Now < _nextAvoidAt && Vector3.Dot( moveDir, _lastAvoidInDir ) > 0.85f )
			return _cachedAvoidOutDir;

		_nextAvoidAt = Time.Now + 0.10f;
		_lastAvoidInDir = moveDir;

		var waist = pos + Vector3.Up * 36f;
		var fwdTr = Scene.Trace.Ray( waist, waist + moveDir * 48f )
			.IgnoreGameObjectHierarchy( ply.GameObject )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();

		if ( fwdTr.Hit )
		{
			var door = fwdTr.GameObject?.GetComponentInParent<ZDoor>();
			if ( door.IsValid() && !door.IsBroken )
			{
				if ( !door.IsOpen && Time.Now >= _nextDoorInteract )
				{
					_nextDoorInteract = Time.Now + 0.9f;
					if ( !door.IsLocked && !door.IsJammed )
					{
						door.Toggle( ply );
						return _cachedAvoidOutDir = moveDir;
					}
					else if ( State is ZBotState.Combat or ZBotState.Chase && ply.Organism.Stamina >= 25f )
					{
						door.Kick( ply, 14f, moveDir );
						return _cachedAvoidOutDir = moveDir * 0.25f;
					}
					else if ( State == ZBotState.Patrol )
					{
						// Don't endlessly rub against a locked/barricaded door during patrol
						PickNewWanderTarget( ply, ZGameManager.Current?.ModeId ?? ZGameModeId.Homicide );
						return _cachedAvoidOutDir = -moveDir;
					}
				}
				return _cachedAvoidOutDir = moveDir;
			}

			// Whisker checks (±35°) to pick the open side without oscillating
			var leftDir = (Rotation.FromYaw( 35f ) * moveDir).WithZ( 0f ).Normal;
			var rightDir = (Rotation.FromYaw( -35f ) * moveDir).WithZ( 0f ).Normal;
			var lTr = Scene.Trace.Ray( waist, waist + leftDir * 52f )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			var rTr = Scene.Trace.Ray( waist, waist + rightDir * 52f )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();

			if ( Time.Now >= _avoidUntil )
			{
				if ( !lTr.Hit && rTr.Hit ) _avoidDir = 1f;
				else if ( lTr.Hit && !rTr.Hit ) _avoidDir = -1f;
				else _avoidDir = lTr.Fraction >= rTr.Fraction ? 1f : -1f;
				_avoidUntil = Time.Now + 0.75f;
			}

			var slide = Vector3.VectorPlaneProject( moveDir, fwdTr.Normal ).WithZ( 0f );
			if ( slide.LengthSquared < 0.08f )
				slide = Vector3.Cross( fwdTr.Normal, Vector3.Up ).WithZ( 0f ) * _avoidDir;
			return _cachedAvoidOutDir = slide.LengthSquared > 0.001f ? slide.Normal : (leftDir * _avoidDir);
		}

		// Low obstacle jump check (crates, curbs, furniture < 34u tall with clear headroom)
		if ( allowJump && ply.Controller.IsOnGround && ply.Organism.Stamina >= 28f && Time.Now >= _nextJumpTry && !ply.IsCrouching )
		{
			var shin = pos + Vector3.Up * 14f;
			var shinTr = Scene.Trace.Ray( shin, shin + moveDir * 30f )
				.IgnoreGameObjectHierarchy( ply.GameObject )
				.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			if ( shinTr.Hit && shinTr.Normal.z < 0.5f )
			{
				var chest = pos + Vector3.Up * 46f;
				var chestTr = Scene.Trace.Ray( chest, chest + moveDir * 34f )
					.IgnoreGameObjectHierarchy( ply.GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
				if ( !chestTr.Hit && ply.Controller.JumpSpeed > 50f )
				{
					_nextJumpTry = Time.Now + 1.1f;
					if ( !ZConVars.InfStamina )
						ply.Organism.Stamina = MathF.Max( 0f, ply.Organism.Stamina - 15f );
					ply.Controller.Jump( Vector3.Up * ply.Controller.JumpSpeed );
				}
			}
		}

		return _cachedAvoidOutDir = moveDir;
	}

	private void TickStuckDetection( ZPlayer ply, Vector3 pos, Vector3 rawMoveDir )
	{
		if ( rawMoveDir.LengthSquared < 0.05f || State is ZBotState.Heal or ZBotState.Idle or ZBotState.DefuseBomb )
		{
			_stuckCheckPos = pos;
			_nextStuckCheck = Time.Now + 0.9f;
			_stuckTicks = 0;
			return;
		}

		if ( Time.Now < _nextStuckCheck ) return;
		_nextStuckCheck = Time.Now + 0.9f;

		float moved = pos.WithZ( 0f ).Distance( _stuckCheckPos.WithZ( 0f ) );
		_stuckCheckPos = pos;

		if ( moved >= 18f )
		{
			_stuckTicks = 0;
			return;
		}

		_stuckTicks++;
		_strafeDir = -_strafeDir;
		_avoidDir = _strafeDir;
		_avoidUntil = Time.Now + 1.0f;
		_nextRepath = 0f;

		if ( _stuckTicks == 1 )
		{
			// Check for any closed door immediately nearby using map-cached doors (zero scene scan!)
			EnsureMapCaches( Scene );
			ZDoor nearDoor = null;
			for ( int i = 0; i < _cachedDoors.Count; i++ )
			{
				var d = _cachedDoors[i];
				if ( d.IsValid() && !d.IsBroken && !d.IsOpen && !d.IsLocked && !d.IsJammed && d.GetDoorCenter().DistanceSquared( pos ) < 95f * 95f )
				{
					nearDoor = d;
					break;
				}
			}
			if ( nearDoor.IsValid() )
				nearDoor.Toggle( ply );
		}
		else if ( _stuckTicks == 2 )
		{
			if ( ply.Controller.IsOnGround && ply.Organism.Stamina >= 25f && ply.Controller.JumpSpeed > 50f && Time.Now >= _nextJumpTry )
			{
				_nextJumpTry = Time.Now + 1.0f;
				if ( !ZConVars.InfStamina )
					ply.Organism.Stamina = MathF.Max( 0f, ply.Organism.Stamina - 15f );
				ply.Controller.Jump( Vector3.Up * ply.Controller.JumpSpeed );
			}
		}
		else
		{
			// Abandon unreachable loot, corner-trapped flee path, or waypoint and pick a fresh target
			if ( State == ZBotState.Loot && _lootTarget.IsValid() )
			{
				_ignoredLoot = _lootTarget;
				_ignoredLootUntil = Time.Now + 12f;
				_lootTarget = null;
			}
			_stuckTicks = 0;
			_pathPoints.Clear();
			_pathIndex = 0;
			if ( State == ZBotState.Patrol && !_hasSpottedEnemy && _hasOpeningSpawnTarget )
			{
				_hasOpeningSpawnTarget = false;
				_openingSpawnReached = true;
			}
			if ( State is ZBotState.Patrol or ZBotState.Loot or ZBotState.Chase or ZBotState.Flee )
				PickNewWanderTarget( ply, ZGameManager.Current?.ModeId ?? ZGameModeId.Homicide );
		}
	}

	private bool IsNavMeshReady()
	{
		return Scene.IsValid() && Scene.NavMesh is { IsEnabled: true, IsGenerating: false };
	}

	private void UpdateNavPath( Vector3 start, Vector3 target )
	{
		if ( !IsNavMeshReady() )
		{
			if ( _pathPoints.Count > 0 ) { _pathPoints.Clear(); _pathIndex = 0; }
			return;
		}

		bool targetMoved = _pathComputedTarget.DistanceSquared( target ) > 64f * 64f;
		bool needCalc = Time.Now >= _nextRepath || targetMoved || _pathPoints.Count == 0 || _pathIndex >= _pathPoints.Count;
		if ( !needCalc ) return;

		_nextRepath = Time.Now + Game.Random.Float( 0.65f, 1.05f );
		_pathComputedTarget = target;
		_pathPoints.Clear();
		_pathIndex = 0;

		try
		{
			var nav = Scene.NavMesh;
			var s = nav.GetClosestPoint( start ) ?? start;
			var t = nav.GetClosestPoint( target ) ?? target;
			var path = nav.CalculatePath( new CalculatePathRequest
			{
				Start = s,
				Target = t
			} );

			if ( path.IsValid && path.Points.Count > 0 )
			{
				foreach ( var pt in path.Points )
					_pathPoints.Add( pt.Position );
				if ( _pathPoints.Count > 1 && _pathPoints[0].WithZ( 0f ).Distance( start.WithZ( 0f ) ) < 28f )
					_pathIndex = 1;
			}
		}
		catch
		{
			// Custom GMod map or regenerating NavMesh — fall back cleanly to whisker steering
			_pathPoints.Clear();
			_pathIndex = 0;
		}
	}

	private bool NeedsLowCeilingCrouch( ZPlayer ply )
	{
		if ( !ply.Controller.IsValid() || !ply.Controller.IsDucking )
		{
			_cachedLowCeiling = false;
			return false;
		}
		if ( Time.Now < _nextCeilingCheckAt ) return _cachedLowCeiling;
		_nextCeilingCheckAt = Time.Now + 0.10f;
		var p = ply.WorldPosition;
		var tr = Scene.Trace.Box( new BBox( new Vector3( -9f, -9f, 0f ), new Vector3( 9f, 9f, 70f ) ), p + Vector3.Up * 2f, p + Vector3.Up * 2f )
			.IgnoreGameObjectHierarchy( ply.GameObject )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		_cachedLowCeiling = tr.StartedSolid;
		return _cachedLowCeiling;
	}

	private static Vector3 GetPlayerCenter( ZPlayer p )
	{
		if ( p.Fake.IsValid() && p.Fake.IsFaked )
			return p.Fake.GetPelvisPosition();
		return p.WorldPosition;
	}

	private static Angles SanitizeAngles( Angles a )
	{
		if ( !float.IsFinite( a.pitch ) || !float.IsFinite( a.yaw ) ) return Angles.Zero;
		float p = Math.Clamp( ZMath.NormalizeAngle( a.pitch ), -75f, 75f );
		float y = ZMath.NormalizeAngle( a.yaw );
		return new Angles( p, y, 0f );
	}
}
