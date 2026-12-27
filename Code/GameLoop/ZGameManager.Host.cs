using Sandbox.Network;

namespace ZCity;

public sealed partial class ZGameManager
{
	private const float BigMapThreshold = 5700f;
	private const int CStrikeCooldownRounds = 5;
	private const string AdminsSaveFile = "zcity/admins.json";
	private const string OwnersSaveFile = "zcity/owners.json";
	private readonly HashSet<ulong> _grantedAdmins = new();
	private readonly HashSet<ulong> _persistedOwners = new();
	private string _lastAppliedOwnersConVar = null;
	private readonly HashSet<Guid> _debugBallisticsWatchers = new();
	private readonly List<ZCustomSpawnRecord> _customSpawns = new();
	private readonly Dictionary<ulong, PlayerMapCarryover> _carryoverPlayers = new();
	private bool _initialMapBootInFlight;
	public bool HasRemoteBallisticsDebugWatcher => _debugBallisticsWatchers.Count > 0;

	// Plain-data cross-scene handoff (ZERO Scene/GameObject/Component/Connection refs so old scenes GC cleanly)
	private sealed class PlayerMapCarryover
	{
		public string RpName;
		public string PreferredRpName;
		public string PreferredOutfit;
		public float Karma;
		public bool IsSpectator;
	}

	private sealed class MapTransitionHandoff
	{
		public string TargetDisplayIdent;
		public string TargetEngineUri;
		public ulong TargetWorkshopId;
		public string PreviousWorkingIdent;
		public string PreviousWorkingUri;
		public ZGameModeId ModeId;
		public ZGameModeId NextModeId;
		public ZHomicideSubMode HomicideSubMode;
		public ZHomicideSubMode NextHomicideSubMode;
		public ZDefenseSubMode DefenseSubMode;
		public ZDefenseSubMode NextDefenseSubMode;
		public bool ApplyNextMode;
		public bool IsFallbackAttempt;
		public int FallbackDepth;
		public string FallbackNotice;
		public Dictionary<ulong, PlayerMapCarryover> Players = new();
	}

	private static MapTransitionHandoff _pendingMapHandoff;
	private static string _lastWorkingMapIdent = "";
	private static string _lastWorkingMapEngineUri = "";
	private static bool _sceneChangeInFlight;

	public void LoadCustomSpawnsForCurrentMap()
	{
		if ( !Networking.IsHost || !Scene.IsValid() ) return;
		_customSpawns.Clear();
		string altKey = ZMapLoader.ResolveAlternateMapKey( CurrentMapName );
		_customSpawns.AddRange( ZCustomSpawnStore.LoadForMap( CurrentMapName, altKey ) );
		ZMapLoader.RebuildCustomSpawnsInScene( Scene, _customSpawns );
		SyncedCustomSpawnsJson = System.Text.Json.JsonSerializer.Serialize( _customSpawns );
		_cachedSpawnsRevision = -1;
	}

	private void SaveAndSyncCustomSpawns()
	{
		if ( !Networking.IsHost || !Scene.IsValid() ) return;
		ZCustomSpawnStore.SaveForMap( CurrentMapName, _customSpawns );
		ZMapLoader.RebuildCustomSpawnsInScene( Scene, _customSpawns );
		SyncedCustomSpawnsJson = System.Text.Json.JsonSerializer.Serialize( _customSpawns );
		_cachedSpawnsRevision = -1;
	}

	private void Server_RequestAddCustomSpawn( int kindInt, Vector3 pos, float yaw )
	{
		if ( !IsAdminCaller() || !Scene.IsValid() ) return;
		if ( !Enum.IsDefined( typeof( ZSpawnKind ), kindInt ) ) return;
		var kind = ZCustomSpawnStore.NormalizeEditorKind( (ZSpawnKind)kindInt );
		var loader = ZMapLoader.FindOrCreate( Scene );
		var finalPos = pos;
		if ( loader.IsValid() && loader.TrySnapToSolidFloor( pos, out var grounded, upProbe: 36f, downDist: 192f ) )
			finalPos = grounded;

		_customSpawns.Add( new ZCustomSpawnRecord
		{
			Kind = (int)kind,
			X = finalPos.x,
			Y = finalPos.y,
			Z = finalPos.z,
			Yaw = yaw
		} );
		SaveAndSyncCustomSpawns();

		int countOfKind = _customSpawns.Count( r => ZCustomSpawnStore.NormalizeToSimpleKind( r.SpawnKind ) == kind );
		var meta = ZCustomSpawnStore.GetMeta( kind );
		var callerPd = Rpc.Caller is not null ? ZPlayerData.For( Rpc.Caller ) : ZPlayerData.For( Connection.Host );
		callerPd?.ActivePlayer?.ChatNotice( $"Placed {meta.ShortLabel} #{countOfKind} (saved)", ZNotifyTone.Good );
	}

	private void Server_RequestRemoveNearestCustomSpawn( Vector3 refPos, int filterKind = -1 )
	{
		if ( !IsAdminCaller() || _customSpawns.Count == 0 ) return;
		ZSpawnKind? filterSimple = filterKind >= 0 && Enum.IsDefined( typeof( ZSpawnKind ), filterKind )
			? ZCustomSpawnStore.NormalizeEditorKind( (ZSpawnKind)filterKind )
			: null;
		int bestIdx = -1;
		float bestDistSq = 260f * 260f;
		for ( int i = 0; i < _customSpawns.Count; i++ )
		{
			if ( filterSimple.HasValue && ZCustomSpawnStore.NormalizeToSimpleKind( _customSpawns[i].SpawnKind ) != filterSimple.Value ) continue;
			float dSq = _customSpawns[i].Position.DistanceSquared( refPos );
			if ( dSq < bestDistSq ) { bestDistSq = dSq; bestIdx = i; }
		}
		var callerPd = Rpc.Caller is not null ? ZPlayerData.For( Rpc.Caller ) : ZPlayerData.For( Connection.Host );
		if ( bestIdx < 0 )
		{
			callerPd?.ActivePlayer?.ChatNotice( "No custom spawn within 260u to delete.", ZNotifyTone.Warn );
			return;
		}
		var removed = _customSpawns[bestIdx];
		_customSpawns.RemoveAt( bestIdx );
		SaveAndSyncCustomSpawns();
		var meta = ZCustomSpawnStore.GetMeta( removed.SpawnKind );
		callerPd?.ActivePlayer?.ChatNotice( $"Removed {meta.ShortLabel} spawn.", ZNotifyTone.Warn );
	}

	private void Server_RequestUndoLastCustomSpawn()
	{
		if ( !IsAdminCaller() || _customSpawns.Count == 0 ) return;
		var removed = _customSpawns[^1];
		_customSpawns.RemoveAt( _customSpawns.Count - 1 );
		SaveAndSyncCustomSpawns();
		var meta = ZCustomSpawnStore.GetMeta( removed.SpawnKind );
		var callerPd = Rpc.Caller is not null ? ZPlayerData.For( Rpc.Caller ) : ZPlayerData.For( Connection.Host );
		callerPd?.ActivePlayer?.ChatNotice( $"Undid {meta.ShortLabel} spawn.", ZNotifyTone.Warn );
	}

	private void Server_RequestClearCustomSpawns( int filterKind = -1 )
	{
		if ( !IsAdminCaller() ) return;
		int before = _customSpawns.Count;
		ZSpawnKind? filterSimple = filterKind >= 0 && Enum.IsDefined( typeof( ZSpawnKind ), filterKind )
			? ZCustomSpawnStore.NormalizeEditorKind( (ZSpawnKind)filterKind )
			: null;
		if ( filterSimple.HasValue )
			_customSpawns.RemoveAll( r => ZCustomSpawnStore.NormalizeToSimpleKind( r.SpawnKind ) == filterSimple.Value );
		else
			_customSpawns.Clear();
		int removed = before - _customSpawns.Count;
		SaveAndSyncCustomSpawns();
		var callerPd = Rpc.Caller is not null ? ZPlayerData.For( Rpc.Caller ) : ZPlayerData.For( Connection.Host );
		string label = filterSimple.HasValue
			? ZCustomSpawnStore.GetMeta( filterSimple.Value ).ShortLabel
			: "ALL custom spawns";
		callerPd?.ActivePlayer?.ChatNotice( $"Cleared {removed} spawn(s) ({label}).", ZNotifyTone.Warn );
	}
	public bool IsSuperAdminCaller() => ZConVars.AdminToolsEnabled && (Rpc.Caller is null || Rpc.Caller == Connection.Host || IsOwnerAdmin( Rpc.Caller ));
	public bool IsAdminCaller() => ZConVars.AdminToolsEnabled && (Rpc.Caller is null || Rpc.Caller == Connection.Host || IsOwnerAdmin( Rpc.Caller ) || IsGrantedAdmin( Rpc.Caller ));

	private void LoadPersistedAdmins()
	{
		if ( !Networking.IsHost ) return;
		_grantedAdmins.Clear();
		try
		{
			if ( FileSystem.Data.FileExists( AdminsSaveFile ) )
			{
				var raw = FileSystem.Data.ReadAllText( AdminsSaveFile );
				var list = System.Text.Json.JsonSerializer.Deserialize<List<ulong>>( raw );
				if ( list is not null )
				{
					foreach ( var sid in list )
						if ( sid > 0 ) _grantedAdmins.Add( sid );
				}
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[ZCity] Failed to load persisted admins: {ex.Message}" );
		}
		PushSyncedAdmins();
	}

	private void SavePersistedAdmins()
	{
		if ( !Networking.IsHost ) return;
		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteAllText( AdminsSaveFile, System.Text.Json.JsonSerializer.Serialize( _grantedAdmins.OrderBy( x => x ).ToList() ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[ZCity] Failed to save persisted admins: {ex.Message}" );
		}
	}

	private void PushSyncedAdmins()
	{
		SyncedAdminsJson = System.Text.Json.JsonSerializer.Serialize( _grantedAdmins.OrderBy( x => x ).ToList() );
	}

	private void LoadPersistedOwners()
	{
		if ( !Networking.IsHost ) return;
		_persistedOwners.Clear();
		try
		{
			if ( FileSystem.Data.FileExists( OwnersSaveFile ) )
			{
				var raw = FileSystem.Data.ReadAllText( OwnersSaveFile );
				using var doc = System.Text.Json.JsonDocument.Parse( raw );
				if ( doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array )
				{
					foreach ( var el in doc.RootElement.EnumerateArray() )
					{
						if ( el.ValueKind == System.Text.Json.JsonValueKind.Number && el.TryGetUInt64( out ulong sidNum ) && sidNum > 100000UL )
							_persistedOwners.Add( sidNum );
						else if ( el.ValueKind == System.Text.Json.JsonValueKind.String && ulong.TryParse( el.GetString()?.Trim(), out ulong sidStr ) && sidStr > 100000UL )
							_persistedOwners.Add( sidStr );
					}
				}
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[ZCity] Failed to load persisted owners: {ex.Message}" );
		}
		SyncConfiguredOwners( force: true );
	}

	private void SavePersistedOwners()
	{
		if ( !Networking.IsHost ) return;
		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteAllText( OwnersSaveFile, System.Text.Json.JsonSerializer.Serialize( _persistedOwners.OrderBy( x => x ).ToList() ) );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[ZCity] Failed to save persisted owners: {ex.Message}" );
		}
	}

	private void SyncConfiguredOwners( bool force = false )
	{
		if ( !Networking.IsHost ) return;
		string raw = ZConVars.ServerOwners ?? "";
		if ( !force && string.Equals( raw, _lastAppliedOwnersConVar, StringComparison.Ordinal ) ) return;
		_lastAppliedOwnersConVar = raw;

		var combined = new SortedSet<ulong>( _persistedOwners );
		if ( !string.IsNullOrWhiteSpace( raw ) )
		{
			var tokens = raw.Split( [',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries );
			foreach ( var t in tokens )
			{
				if ( ulong.TryParse( t.Trim(), out ulong sid ) && sid > 100000UL )
					combined.Add( sid );
			}
		}
		SyncedOwnersJson = System.Text.Json.JsonSerializer.Serialize( combined.ToList() );
	}

	private void Server_RequestSetOwner( ulong targetSteamId, bool grant )
	{
		if ( !IsSuperAdminCaller() || targetSteamId <= 100000UL ) return;
		if ( !grant && Connection.Host is not null && Connection.Host.SteamId == targetSteamId )
		{
			Log.Info( $"[ZCity] Cannot revoke host owner {targetSteamId}." );
			return;
		}

		bool changed = grant ? _persistedOwners.Add( targetSteamId ) : _persistedOwners.Remove( targetSteamId );
		if ( changed )
		{
			SavePersistedOwners();
			SyncConfiguredOwners( force: true );
		}

		var targetPd = ZPlayerData.All().FirstOrDefault( p => !p.IsBot && p.SteamId == targetSteamId );
		string label = targetPd.IsValid() ? $"{targetPd.DisplayName} ({targetSteamId})" : targetSteamId.ToString();
		string msg = grant ? $"[OWNER] Granted owner (superadmin) permissions to {label}." : $"[OWNER] Revoked owner (superadmin) permissions from {label}.";
		Log.Info( $"[ZCity] {msg}" );

		var callerPd = Rpc.Caller is not null ? ZPlayerData.For( Rpc.Caller ) : ZPlayerData.For( Connection.Host );
		callerPd?.ActivePlayer?.ChatNotice( msg, grant ? ZNotifyTone.Good : ZNotifyTone.Warn );
		if ( targetPd.IsValid() && targetPd != callerPd )
			targetPd.ActivePlayer?.ChatNotice( grant ? "You were granted OWNER (superadmin) permissions on this server." : "Your OWNER (superadmin) permissions were revoked.", grant ? ZNotifyTone.Good : ZNotifyTone.Warn, silent: false );
	}

	private void Server_RequestSetAdmin( ulong targetSteamId, bool grant )
	{
		if ( !IsSuperAdminCaller() || targetSteamId == 0 ) return;
		if ( !grant && (IsOwnerAdminSteamId( targetSteamId ) || (Connection.Host is not null && Connection.Host.SteamId == targetSteamId)) )
		{
			Log.Info( $"[ZCity] Cannot revoke superadmin {targetSteamId}." );
			return;
		}

		bool changed = grant ? _grantedAdmins.Add( targetSteamId ) : _grantedAdmins.Remove( targetSteamId );
		if ( changed )
		{
			SavePersistedAdmins();
			PushSyncedAdmins();
		}

		var targetPd = ZPlayerData.All().FirstOrDefault( p => !p.IsBot && p.SteamId == targetSteamId );
		string label = targetPd.IsValid() ? $"{targetPd.DisplayName} ({targetSteamId})" : targetSteamId.ToString();
		string msg = grant ? $"[ADMIN] Granted admin permissions to {label}." : $"[ADMIN] Revoked admin permissions from {label}.";
		Log.Info( $"[ZCity] {msg}" );
		if ( !grant && targetPd.IsValid() && targetPd.Network.Owner is not null )
			_debugBallisticsWatchers.Remove( targetPd.Network.Owner.Id );

		var callerPd = Rpc.Caller is not null ? ZPlayerData.For( Rpc.Caller ) : ZPlayerData.For( Connection.Host );
		callerPd?.ActivePlayer?.ChatNotice( msg, grant ? ZNotifyTone.Good : ZNotifyTone.Warn );
		if ( targetPd.IsValid() && targetPd != callerPd )
			targetPd.ActivePlayer?.ChatNotice( grant ? "You were granted ADMIN permissions on this server." : "Your ADMIN permissions were revoked.", grant ? ZNotifyTone.Good : ZNotifyTone.Warn, silent: false );
	}

	private void Server_RequestSetDebugBallisticsWatch( bool enabled )
	{
		if ( Rpc.Caller is null || Rpc.Caller == Connection.Host ) return;
		if ( enabled && !IsAdminCaller() )
		{
			_debugBallisticsWatchers.Remove( Rpc.Caller.Id );
			return;
		}
		if ( enabled ) _debugBallisticsWatchers.Add( Rpc.Caller.Id );
		else _debugBallisticsWatchers.Remove( Rpc.Caller.Id );
	}
	private readonly record struct RotationEntry( ZGameModeId Mode, ZHomicideSubMode HomicideSub = ZHomicideSubMode.Standard );

	private sealed class CStrikeCarryover
	{
		public List<ZWeaponItem> Items = new();
		public Dictionary<string, int> Ammo = new( StringComparer.OrdinalIgnoreCase );
		public List<(string Id, float Dur)> Armors = new();
		public bool HasSling;
		public bool HasFlashlight;
	}

	private float _nextLogicTick;
	private float _policeAt;
	private float _swatAt;
	private int _spawnedPoliceCount;
	private float _crisisSwatSpawnAt;
	private bool _crisisSwatSpawned;
	private float _nextLootTick;
	private float _nextLootPropTick;
	private float _nextFearEvent;
	private float _nextFearStuffTick;
	private float _nextSniperTick;
	private float _nextWaveAt;
	private float _mapPlayRadius = 760f;
	private int _nextBotId = 1;
	private readonly HashSet<Guid> _manualBotIds = new();
	private readonly Dictionary<Guid, float> _botChatCooldown = new();
	private float _emptyServerSince;
	private float _nextBackfillTick;
	private float _nextGlobalBotChatAt;
	private float _lastRoundEndChatAt;
	private static readonly string[] BotNicknamePool =
	[
		"Artem", "maks_07", "Danya", "Sanya", "kirillka", "vitya", "nikita_k", "Ilya",
		"Vlad", "egorka", "pavel", "roma_99", "stason", "denis", "temka", "kosta",
		"zhenya", "gleb", "matvey", "fedor", "misha", "olegator", "dimon", "serega",
		"kex", "nazar", "timur", "yarik", "slava", "anton", "boris", "ruslan",
		"margo", "alina", "nastya", "dasha", "ksusha", "lera", "sonya", "vika",
		"Alex", "Mike", "chris_t", "sam", "dylan", "jake", "noah", "emma", "kate", "leo"
	];
	private int _cstrikeWinsT;
	private int _cstrikeWinsCT;
	private bool _mapLoadRecoveryInFlight;
	private string _traitorWords = "crate / death";
	private string _dmSharedGun = "weapon_m4a1";
	private ZGameModeId _lastSetupMode = ZGameModeId.Homicide;
	private ZHomicideSubMode _nextHomicideSubMode = ZHomicideSubMode.Standard;
	private ZDefenseSubMode _nextDefenseSubMode = ZDefenseSubMode.Standard;
	private readonly Dictionary<Guid, Dictionary<Guid, float>> _harmDone = new();
	private readonly Dictionary<Guid, Dictionary<Guid, float>> _karmaLost = new();
	private readonly Dictionary<Guid, float> _dmTotalHarm = new();
	private readonly Dictionary<Guid, string> _playerSubClasses = new();
	private readonly Dictionary<Guid, CStrikeCarryover> _cstrikeCarryover = new();
	private readonly HashSet<Guid> _rtvCallers = new();
	private readonly Dictionary<Guid, string> _rtvBallots = new();
	private readonly Dictionary<Guid, float> _rtvCooldown = new();
	private readonly Dictionary<Guid, int> _coopPossessions = new();
	private readonly List<string> _rtvOptions = new();
	private readonly List<string> _rtvPlayedMaps = new();
	private readonly Dictionary<string, int> _rtvPopularity = new( StringComparer.OrdinalIgnoreCase );
	private readonly List<RotationEntry> _rotationQueue = new();
	private readonly List<ZGameModeId> _recentModes = new();
	private readonly List<ZPlayerData> _managedPlayers = new( 32 );
	private readonly List<ZPlayerData> _tickAllPlayers = new( 32 );
	private readonly List<ZPlayerData> _tickAlivePlayers = new( 32 );
	private readonly List<ZSpawnPoint> _cachedSpawns = new( 64 );
	private readonly List<ZSpawnPoint> _spawnCandidates = new( 64 );
	private readonly List<Vector3> _spawnExistingPos = new( 32 );
	private int _cachedSpawnsRevision = -1;
	private int _lastWaitingBannerCount = -1;
	private bool _hasActiveFearStalker;
	private string _rotationMapName = "";
	private bool _manualNextModeOverride;
	private bool _rtvHistoryLoaded;
	private bool _rtvQueuedForNextRound;
	private float _rtvLoadAt;
	private string _rtvPendingMap = "";
	// Exact 28 traitor codewords from gamemodes/zcity/gamemode/modes/homicide/sv_homicide.lua:207-236
	private static readonly string[] TraitorWordPool =
	[
		"crate", "death", "man", "revolver", "door", "pistol", "traitor", "gunman",
		"ak rifle", "bomb", "cyanide", "knife", "pipe", "axe", "usp pistol", "ar15 rifle",
		"kar98k rifle", "grenade", "outside", "building", "ammo", "bandage", "medkit", "painkillers",
		"shotgun", "melancholic", "poison", "murder"
	];

	// Exact 32 sharp pain screams from lua/homigrad/sh_status_messages.lua:27-59
	private static readonly string[] SharpPainScreams =
	[
		"AAAHH", "AAAH", "AAaaAH", "AAaaAH", "AAaaAAAGH", "AAaaAH", "AAaAaaH", "AAAAAaaH",
		"AAaaAHHHH", "AAaAA", "AAAAAa", "AAAAaAAAaaaaghh", "AAAaaAa", "AaaAAaghf", "aaAaaAaff", "aaahhh",
		"AAAaaGHHH", "AAAaaAAHH", "AAAaaAAAAAaGHHHH", "AAAaaAAAAAaGHAAAHHH", "AAAaaAAAAAaGHHAAAAAAHH", "AAAaaAAAAAaGHHHH",
		"AAAaaAAAaaAAAaGHHHH", "AAAaaAAAaaAAAaAAAAAAAGHHHH", "AAAaaAAAAAaGHHHH", "AAAaaAAAAAAAAAHHH",
		"AAAaaAAAAAaGHAaaaHH", "AAAaaAAAAAaAaaaaaAAAAHH", "AAAaaAAAAAaAAAAAAAADGHHHH",
		"AAAaaAAAaaAAAaAAAAAAAAAAAAGGGGGGAGHHHH", "AAAaaAAAaaAAAaAAAAAAAAAAAAAAAAAAH"
	];

	private void Server_OnStart()
	{
		if ( Application.IsDedicatedServer && !Networking.IsActive )
		{
			string lobbyName = string.IsNullOrWhiteSpace( LaunchArguments.ServerName ) ? "Z-City" : LaunchArguments.ServerName;
			int lobbyMaxPlayers = LaunchArguments.MaxPlayers > 0 ? LaunchArguments.MaxPlayers : 32;
			string privStr = (ZConVars.ServerPrivacy ?? "public").Trim().ToLowerInvariant();
			var privacy = privStr switch
			{
				"friends" or "friendsonly" => LobbyPrivacy.FriendsOnly,
				"private" => LobbyPrivacy.Private,
				_ => LobbyPrivacy.Public
			};
			Log.Info( $"[Z-City] Creating dedicated server lobby '{lobbyName}' (max {lobbyMaxPlayers}, privacy={privacy})..." );
			Networking.CreateLobby( new LobbyConfig
			{
				Name = lobbyName,
				MaxPlayers = lobbyMaxPlayers,
				Privacy = privacy,
				Hidden = false
			} );
		}

		if ( Networking.IsHost )
		{
			HostAuthVerified = true;
			ZWeaponController.DebugForceAds = false;
			ZBotController.BotsPacified = false;
			LoadPersistedOwners();
			LoadPersistedAdmins();

			// If launched directly onto the empty bootstrap scene (e.g. dedicated server without +map),
			// transition natively via Game.ChangeSceneAsync to the default Workshop map so Application.Map
			// and Workshop package requirements are registered cleanly for all joining clients.
			if ( ZMapLoader.IsBootstrapScene( Scene ) )
			{
				IsNativeSceneMap = false;
				var launchMap = LaunchArguments.Map;
				string bootTarget = !string.IsNullOrWhiteSpace( launchMap ) && ZMapLoader.IsWorkshopMapIdent( launchMap )
					? launchMap.Trim()
					: ZMapLoader.DefaultMapId;
				CurrentMapName = ZMapLoader.NormalizeMapNamePublic( bootTarget );
				CurrentMapGeneration = 1;
				_initialMapBootInFlight = true;
				_ = BootFromBootstrapSceneAsync( bootTarget );
				return;
			}

			var handoff = _pendingMapHandoff;
			_pendingMapHandoff = null;
			_carryoverPlayers.Clear();
			if ( handoff?.Players is not null )
			{
				foreach ( var kv in handoff.Players )
					_carryoverPlayers[kv.Key] = kv.Value;
			}

			string initialMap = !string.IsNullOrWhiteSpace( handoff?.TargetDisplayIdent )
				? ZMapLoader.NormalizeMapNamePublic( handoff.TargetDisplayIdent )
				: ZMapLoader.ResolveNativeSceneMapName( Scene );

			IsNativeSceneMap = true;
			CurrentMapName = initialMap;
			CurrentMapGeneration = Math.Max( 1, CurrentMapGeneration + 1 );
			_initialMapBootInFlight = true;
			_ = BootHostWithNativeSceneAsync( initialMap, handoff );
		}
	}

	private void Server_OnDestroy()
	{
		_harmDone.Clear();
		_karmaLost.Clear();
		_dmTotalHarm.Clear();
		_playerSubClasses.Clear();
		_cstrikeCarryover.Clear();
		_rtvCallers.Clear();
		_rtvBallots.Clear();
		_rtvCooldown.Clear();
		_coopPossessions.Clear();
		_rtvOptions.Clear();
		_rtvPlayedMaps.Clear();
		_rtvPopularity.Clear();
		_rotationQueue.Clear();
		_recentModes.Clear();
		_managedPlayers.Clear();
		_carryoverPlayers.Clear();
		_customSpawns.Clear();
		_tickAllPlayers.Clear();
		_tickAlivePlayers.Clear();
		_cachedSpawns.Clear();
		_spawnCandidates.Clear();
		_spawnExistingPos.Clear();
		_manualBotIds.Clear();
		_botChatCooldown.Clear();
		_emptyServerSince = 0f;
	}

	private void Server_OnFixedUpdate()
	{
		if ( !Networking.IsHost || _initialMapBootInFlight ) return;
		HostSimTime = Time.Now;
		ZBallistics.RecordLagCompSample( Scene );
	}

	private float _nextBroadcastAt;
	private bool _dmZoneAnnounced;

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost || _initialMapBootInFlight ) return;

		// Smooth continuous DM zone shrink & instant-kill enforcement every frame
		if ( ModeId == ZGameModeId.DM && State == ZRoundState.Active && DmZoneActive )
		{
			if ( Time.Now > RoundStartTime + 20f )
			{
				if ( !_dmZoneAnnounced )
				{
					_dmZoneAnnounced = true;
					BroadcastAnnouncement( "COMBAT ZONE IS SHRINKING!", ZNotifyTone.Danger );
				}
				float frac = Math.Clamp( (Time.Now - (RoundStartTime + 20f)) / 120f, 0f, 1f );
				ZoneRadius = MathF.Max( 80f, DmZoneStartRadius * (1f - frac * 0.975f) );
			}

			var zcFlat = ZoneCenter.WithZ( 0f );
			var allPlayers = ZPlayerData.All();
			for ( int i = 0; i < allPlayers.Count; i++ )
			{
				var pd = allPlayers[i];
				if ( !pd.IsValid() || pd.IsSpectator ) continue;
				var p = pd.ActivePlayer;
				if ( !p.IsValid() || !p.Organism.IsValid() || !p.Organism.Alive ) continue;
				Vector3 bodyPos = p.Fake?.IsFaked == true ? p.Fake.GetPelvisPosition() : p.WorldPosition;
				if ( !float.IsFinite( bodyPos.x ) || !float.IsFinite( bodyPos.y ) || !float.IsFinite( bodyPos.z ) )
					bodyPos = p.WorldPosition;
				if ( bodyPos.WithZ( 0f ).Distance( zcFlat ) > ZoneRadius )
				{
					foreach ( var door in Scene.GetAllComponents<ZDoor>() )
					{
						if ( door.IsValid() && !door.IsBroken && door.WorldPosition.Distance( bodyPos ) <= 120f )
							door.BlastOpen( (door.WorldPosition - bodyPos).Normal );
					}
					p.ChatNotice( "You were killed by the combat zone!", ZNotifyTone.Danger, silent: false, key: "zone", cooldown: 2f );
					p.Organism.LastDeathCause = "Killed by combat zone";
					p.Organism.LastAttacker = null;
					p.Organism.LastAttackerWeapon = "zone";
					p.Organism.KillOrganism();
				}
			}
		}

		if ( Time.Now < _nextLogicTick ) return;
		_nextLogicTick = Time.Now + 0.5f;
		SyncConfiguredOwners();
		string broadcastMsg = ZConVars.BroadcastMessage?.Trim();
		if ( !string.IsNullOrEmpty( broadcastMsg ) )
		{
			float interval = MathF.Max( 30f, ZConVars.BroadcastInterval );
			if ( _nextBroadcastAt <= 0f )
			{
				_nextBroadcastAt = Time.Now + interval;
			}
			else if ( Time.Now >= _nextBroadcastAt )
			{
				_nextBroadcastAt = Time.Now + interval;
				BroadcastAnnouncement( broadcastMsg, ZNotifyTone.Info );
			}
		}
		else
		{
			_nextBroadcastAt = 0f;
		}
		TickRtv();
		TickBotBackfill( immediate: false );
		TickStateMachine();
		BuyTimeRemaining = ModeId is ZGameModeId.TDM or ZGameModeId.CStrike
			&& State is ZRoundState.Preparing or ZRoundState.Active
			&& BuyEndTime > 0f
			? MathF.Max( 0f, BuyEndTime - Time.Now )
			: 0f;
	}

	private async Task BootFromBootstrapSceneAsync( string bootTarget )
	{
		try
		{
			await Task.Frame();
			if ( !IsValid || !Networking.IsHost || !Scene.IsValid() ) return;

			// On dedicated servers, Networking.CreateLobby() connects to Steam GameServer asynchronously.
			// Sandbox.Storage.QueryAsync (used by SceneLoadOptions.ExistsAsync for workshop://<id>) requires
			// SteamNative.GameServer.IsAvailable(), which is only ready AFTER "Connected to Steam" sets
			// Sandbox.Utility.Steam.SteamId and Networking completes "Server started!".
			if ( Application.IsDedicatedServer )
			{
				Log.Info( $"[Z-City] Bootstrap scene active — waiting for Steam GameServer login before loading Workshop map: {bootTarget}" );
				ulong serverSteamId = 0;
				for ( int i = 0; i < 300; i++ )
				{
					if ( !IsValid || !Networking.IsHost || !Scene.IsValid() ) return;
					try { serverSteamId = (ulong)Sandbox.Utility.Steam.SteamId; } catch { serverSteamId = 0; }
					if ( serverSteamId != 0 && Networking.IsActive && !Networking.IsConnecting )
						break;
					await Task.DelaySeconds( 0.1f );
				}

				// Let Bootstrap Networking / "Server started!" finish cleanly (~1.0s after "Connected to Steam")
				await Task.DelaySeconds( 1.25f );
				if ( !IsValid || !Networking.IsHost || !Scene.IsValid() ) return;
				Log.Info( $"[Z-City] Steam GameServer ready (SteamID={serverSteamId}) — natively changing scene to Workshop map: {bootTarget}" );
			}
			else
			{
				Log.Info( $"[Z-City] Bootstrap scene active — natively changing scene to Workshop map: {bootTarget}" );
			}

			bool ok = false;
			for ( int attempt = 1; attempt <= 4; attempt++ )
			{
				if ( !IsValid || !Networking.IsHost || !Scene.IsValid() ) return;
				ok = await Server_ChangeMapInternalAsync( bootTarget, advanceNextMode: false, isFallback: false, fallbackDepth: 0 );
				if ( ok ) return;
				if ( attempt < 4 )
				{
					Log.Warning( $"[Z-City] Bootstrap map load attempt {attempt}/4 failed for '{bootTarget}' — retrying in 1.5s..." );
					await Task.DelaySeconds( 1.5f );
				}
			}

			if ( !ok && IsValid && Networking.IsHost && !ZMapLoader.IsSameMap( bootTarget, ZMapLoader.DefaultMapId ) )
			{
				Log.Warning( $"[Z-City] Initial map '{bootTarget}' failed — falling back to default map {ZMapLoader.DefaultMapId}." );
				await Server_ChangeMapInternalAsync( $"workshop://{ZMapLoader.DefaultMapWorkshopId}", advanceNextMode: false, isFallback: true, fallbackDepth: 1 );
			}
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Z-City] Bootstrap map transition error: {ex.Message}" );
		}
	}

	private async Task BootHostWithNativeSceneAsync( string initialMap, MapTransitionHandoff handoff )
	{
		try
		{
			var loader = ZMapLoader.FindOrCreate( Scene );
			if ( loader.IsValid() )
				await loader.PrepareLoadedSceneMapAsync( initialMap, isServerBoot: true );

			if ( !IsValid || !Networking.IsHost || !Scene.IsValid() ) return;

			CurrentMapName = ZMapLoader.NormalizeMapNamePublic( initialMap );
			ZMapLoader.CurrentMapName = CurrentMapName;
			LoadCustomSpawnsForCurrentMap();

			int activeSpawns = GetCachedActiveSpawns().Count;
			if ( activeSpawns <= 0 )
			{
				int depth = handoff?.FallbackDepth ?? 0;
				string curTitle = ZMapLoader.ResolveWorkshopTitle( CurrentMapName );
				Log.Warning( $"[Z-City] Loaded map '{CurrentMapName}' produced 0 grounded spawn points (fallbackDepth={depth})." );

				if ( depth < 2 )
				{
					string rollbackTarget = null;
					string rollbackLabel = "";
					string prevUri = !string.IsNullOrWhiteSpace( handoff?.PreviousWorkingUri ) ? handoff.PreviousWorkingUri : _lastWorkingMapEngineUri;
					string prevIdent = !string.IsNullOrWhiteSpace( handoff?.PreviousWorkingIdent ) ? handoff.PreviousWorkingIdent : _lastWorkingMapIdent;

					if ( !string.IsNullOrWhiteSpace( prevUri ) && !ZMapLoader.IsSameMap( prevIdent, CurrentMapName ) )
					{
						rollbackTarget = prevUri;
						rollbackLabel = ZMapLoader.ResolveWorkshopTitle( prevIdent );
					}
					else if ( !ZMapLoader.IsSameMap( CurrentMapName, ZMapLoader.DefaultMapId ) )
					{
						rollbackTarget = $"workshop://{ZMapLoader.DefaultMapWorkshopId}";
						rollbackLabel = ZMapLoader.DefaultMapTitle;
					}

					if ( !string.IsNullOrWhiteSpace( rollbackTarget ) )
					{
						string notice = $"Карта '{curTitle}' не содержит валидных спавнов/пола — выполнен автооткат на {rollbackLabel}.";
						BroadcastAnnouncement( notice, ZNotifyTone.Warn );
						bool rolled = await Server_ChangeMapInternalAsync( rollbackTarget, advanceNextMode: false, isFallback: true, fallbackDepth: depth + 1, fallbackNotice: notice );
						if ( rolled ) return;
					}
				}
			}

			// Mark this map as the latest verified working map for future rollback safety
			_lastWorkingMapIdent = CurrentMapName;
			ulong curWid = handoff?.TargetWorkshopId > 0 ? handoff.TargetWorkshopId : ZMapLoader.ResolveKnownWorkshopId( CurrentMapName );
			_lastWorkingMapEngineUri = !string.IsNullOrWhiteSpace( handoff?.TargetEngineUri )
				? handoff.TargetEngineUri
				: (curWid > 0 ? $"workshop://{curWid}" : CurrentMapName);

			_initialMapBootInFlight = false;
			EnsureHostPlayerData();

			// Ensure any already-active remote clients that finished loading before boot completed get PlayerData
			foreach ( var conn in Connection.All )
			{
				if ( conn is null || conn == Connection.Host || !conn.IsActive ) continue;
				if ( ZPlayerData.For( conn ) is null )
					Server_OnActive( conn );
			}

			TickBotBackfill( immediate: true );

			InitializeInitialRotation();
			if ( handoff is not null )
			{
				if ( handoff.ApplyNextMode )
				{
					ModeId = handoff.NextModeId;
					HomicideSubMode = handoff.NextHomicideSubMode;
					DefenseSubMode = handoff.NextDefenseSubMode;
				}
				else
				{
					ModeId = handoff.ModeId;
					HomicideSubMode = handoff.HomicideSubMode;
					DefenseSubMode = handoff.DefenseSubMode;
				}
				if ( !ZConVars.AdminToolsEnabled && ModeId == ZGameModeId.Sandbox )
					ModeId = ZGameModeId.Homicide;
			}

			if ( !string.IsNullOrWhiteSpace( handoff?.FallbackNotice ) )
				BroadcastAnnouncement( handoff.FallbackNotice, ZNotifyTone.Warn );

			int activePlayers = CountActiveNonSpectators();
			if ( activePlayers >= MinPlayersToStart || (ZConVars.AdminToolsEnabled && ModeId == ZGameModeId.Sandbox) )
				BeginPreparing( forceFreshMatch: true );
			else
				EnterWaitingState();
		}
		catch ( Exception ex )
		{
			_initialMapBootInFlight = false;
			Log.Warning( $"[Z-City] Native scene map boot error: {ex.Message}" );
		}
	}
	private void EnsureHostPlayerData()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Connection.Host is not null && ZPlayerData.For( Connection.Host ) is null )
			Server_OnActive( Connection.Host );
	}

	private void SyncManagedPlayersIfEmpty()
	{
		if ( _managedPlayers.Count > 0 || !Scene.IsValid() ) return;
		foreach ( var pd in Scene.GetAllComponents<ZPlayerData>() )
		{
			if ( pd.IsValid() ) _managedPlayers.Add( pd );
		}
	}

	private int CountActiveNonSpectators()
	{
		SyncManagedPlayersIfEmpty();
		int count = 0;
		for ( int i = _managedPlayers.Count - 1; i >= 0; i-- )
		{
			var pd = _managedPlayers[i];
			if ( !pd.IsValid() ) { _managedPlayers.RemoveAt( i ); continue; }
			if ( !pd.IsSpectator ) count++;
		}
		return count;
	}

	private void FillNonSpectatorPlayers( List<ZPlayerData> dest )
	{
		dest.Clear();
		SyncManagedPlayersIfEmpty();
		for ( int i = _managedPlayers.Count - 1; i >= 0; i-- )
		{
			var pd = _managedPlayers[i];
			if ( !pd.IsValid() ) { _managedPlayers.RemoveAt( i ); continue; }
			if ( !pd.IsSpectator ) dest.Add( pd );
		}
	}

	private List<ZSpawnPoint> GetCachedActiveSpawns()
	{
		if ( !Scene.IsValid() ) { _cachedSpawns.Clear(); return _cachedSpawns; }
		int rev = ZMapLoader.MapLoadRevision;
		bool needsRefresh = rev != _cachedSpawnsRevision || _cachedSpawns.Count == 0;
		if ( !needsRefresh )
		{
			for ( int i = 0; i < _cachedSpawns.Count; i++ )
			{
				if ( !_cachedSpawns[i].IsValid() || !_cachedSpawns[i].Active ) { needsRefresh = true; break; }
			}
		}
		if ( needsRefresh )
		{
			_cachedSpawns.Clear();
			foreach ( var sp in Scene.GetAllComponents<ZSpawnPoint>() )
			{
				if ( sp.IsValid() && sp.Active ) _cachedSpawns.Add( sp );
			}
			_cachedSpawnsRevision = rev;
		}
		return _cachedSpawns;
	}

	private void Server_OnActive( Connection channel )
	{
		if ( !Networking.IsHost ) return;
		var existing = ZPlayerData.For( channel );
		if ( existing.IsValid() ) return;

		var go = new GameObject( true, $"PlayerData_{channel.DisplayName}" );
		var pd = go.AddComponent<ZPlayerData>();
		// Single unified networked Voice component per human player (s&box VoiceChatSystem caches the FIRST
		// non-proxy Voice as LocalVoice permanently, so one unified component serves BOTH living 3D proximity/radio & dead 2D spectator chat!)
		var voice = go.AddComponent<ZProximityVoice>();
		voice.WorldspacePlayback = true;
		voice.Distance = ZPlayerVoice.NormalProximityDistance;
		voice.Falloff = ZPlayerVoice.ProximityFalloff;
		voice.Mode = Voice.ActivateMode.PushToTalk;
		voice.PushToTalkInput = "Voice";
		voice.LipSync = true;
		pd.DisplayName = channel.DisplayName;
		pd.SteamId = channel.SteamId;
		pd.RpName = ZAppearanceDatabase.RandomRpName();
		pd.OutfitId = ZAppearanceDatabase.RandomCivilian().Id;
		pd.PreferredOutfit = pd.OutfitId;
		pd.NameColor = new ColorHsv( Game.Random.Float( 0f, 360f ), 0.45f, 0.92f ).ToColor();
		pd.Karma = 100f;
		pd.Money = ModeId == ZGameModeId.TDM ? 6500 : ModeId == ZGameModeId.CStrike ? 1000 : (ModeId == ZGameModeId.Sandbox && ZConVars.AdminToolsEnabled) ? 99999 : 0;
		if ( channel.SteamId > 0 && _carryoverPlayers.Remove( channel.SteamId, out var co ) && co is not null )
		{
			if ( !string.IsNullOrWhiteSpace( co.RpName ) ) pd.RpName = co.RpName;
			if ( !string.IsNullOrWhiteSpace( co.PreferredRpName ) ) pd.PreferredRpName = co.PreferredRpName;
			if ( !string.IsNullOrWhiteSpace( co.PreferredOutfit ) )
			{
				pd.PreferredOutfit = co.PreferredOutfit;
				pd.OutfitId = co.PreferredOutfit;
			}
			pd.Karma = Math.Clamp( co.Karma, 0f, 150f );
			pd.IsSpectator = co.IsSpectator;
		}
		go.NetworkSpawn( channel );
		if ( !_managedPlayers.Contains( pd ) ) _managedPlayers.Add( pd );

		// Reconcile dynamic backfill smoothly (yields dead/waiting auto-bots immediately; live bots wait for next round)
		TickBotBackfill( immediate: true );

		// Hold early arrivals as spectators only while server finishes post-load NavMesh/spawns (or if spectator preference carried over)
		if ( _initialMapBootInFlight || ZMapLoader.IsLoadingMap || pd.IsSpectator )
		{
			SpawnSpectator( channel );
			return;
		}

		SpawnClientIntoCurrentMatch( pd, channel, allowActiveLateJoin: false );
	}

	private ZPlayerData SelectBotToKickForBalance( bool autoOnly = false, bool deadOnly = false )
	{
		var allValid = ZPlayerData.All().Where( p => p.IsValid() && !p.IsSpectator ).ToList();
		var bots = allValid.Where( p => p.IsBot
			&& (!autoOnly || !_manualBotIds.Contains( p.GameObject.Id ))
			&& (!deadOnly || !p.IsAlive) ).ToList();
		if ( bots.Count == 0 )
		{
			return ZPlayerData.All().FirstOrDefault( p => p.IsValid() && p.IsBot
				&& (!autoOnly || !_manualBotIds.Contains( p.GameObject.Id ))
				&& (!deadOnly || !p.IsAlive) );
		}

		if ( State is ZRoundState.Preparing or ZRoundState.Active )
		{
			var teamCounts = new Dictionary<ZTeam, int>();
			foreach ( var x in allValid )
			{
				if ( x.Team is ZTeam.None or ZTeam.Neutral ) continue;
				teamCounts[x.Team] = teamCounts.GetValueOrDefault( x.Team ) + 1;
			}
			if ( teamCounts.Count >= 2 )
			{
				var bestBot = bots
					.OrderByDescending( b => teamCounts.GetValueOrDefault( b.Team ) )
					.ThenBy( b => b.IsAlive ? 1 : 0 )
					.FirstOrDefault();
				if ( bestBot.IsValid() ) return bestBot;
			}
		}
		return bots.OrderBy( b => b.IsAlive ? 1 : 0 ).FirstOrDefault();
	}

	private static bool PickBalancedSideA( ZPlayerData joiningPd, ZTeam teamA, ZTeam teamB )
	{
		int countA = 0, countB = 0, humansA = 0, humansB = 0;
		foreach ( var x in ZPlayerData.All() )
		{
			if ( !x.IsValid() || x.IsSpectator || x == joiningPd ) continue;
			if ( x.Team == teamA ) { countA++; if ( !x.IsBot ) humansA++; }
			else if ( x.Team == teamB ) { countB++; if ( !x.IsBot ) humansB++; }
		}
		if ( countA != countB ) return countA < countB;
		if ( joiningPd is { IsBot: false } && humansA != humansB ) return humansA < humansB;
		return Game.Random.Int( 0, 1 ) == 0;
	}

	private void SpawnClientIntoCurrentMatch( ZPlayerData pd, Connection channel, bool allowActiveLateJoin )
	{
		if ( !Networking.IsHost || !pd.IsValid() || pd.IsSpectator ) return;
		bool canJoinRound = State == ZRoundState.Preparing || allowActiveLateJoin;

		if ( ModeId == ZGameModeId.Sandbox && ZConVars.AdminToolsEnabled )
		{
			pd.Role = ZRole.Sandbox;
			pd.Team = ZTeam.Neutral;
			pd.PlayerClass = ZPlayerClassId.Default;
			pd.Money = 99999;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
			GiveSandboxLoadout( p, isBot: false );
		}
		else if ( State == ZRoundState.Waiting || ModeId == ZGameModeId.Sandbox )
		{
			SpawnWaitingPlayer( pd );
		}
		else if ( canJoinRound && ModeId is ZGameModeId.Homicide or ZGameModeId.HomicideFear )
		{
			pd.Role = ZRole.Innocent;
			pd.Team = ZTeam.Innocent;
			pd.PlayerClass = ZPlayerClassId.Default;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player, freeze: IsPlayersFrozen );
			p?.Inventory?.Give( "weapon_bandage_sh", 0 );
			if ( p.IsValid() && (ModeId == ZGameModeId.HomicideFear || HomicideSubMode == ZHomicideSubMode.Fear) )
				p.FlashlightOn = true;
		}
		else if ( canJoinRound && ModeId is ZGameModeId.TDM or ZGameModeId.CStrike )
		{
			bool teamT = PickBalancedSideA( pd, ZTeam.Terrorist, ZTeam.Police );
			pd.Role = teamT ? ZRole.Terrorist : ZRole.SWAT;
			pd.Team = teamT ? ZTeam.Terrorist : ZTeam.Police;
			pd.PlayerClass = teamT ? ZPlayerClassId.Terrorist : ZPlayerClassId.SWAT;
			pd.Money = ModeId == ZGameModeId.TDM ? 6500 : 1000;
			var mate = ZPlayerData.All().FirstOrDefault( x => x != pd && x.Team == pd.Team && x.RadioChannelTenths > 0 );
			if ( mate.IsValid() ) pd.SetRadioChannel( mate.RadioChannelTenths );

			var p = SpawnPlayerForData( pd, teamT ? ZSpawnKind.TeamA : ZSpawnKind.TeamB, freeze: IsPlayersFrozen );
			if ( p.IsValid() && p.Inventory.IsValid() )
			{
				p.Armor?.ClearAll();
				p.Inventory.HasSling = true;
				p.Inventory.HasFlashlight = true;
				p.Inventory.Give( "weapon_melee", 0 );
				p.Inventory.Give( "weapon_bandage_sh", 0 );
				p.Inventory.Give( "weapon_tourniquet", 0 );
				p.Inventory.Give( "weapon_walkie_talkie", 0 );
				p.Inventory.SelectSlot( 0 );
				SendRoleIntro( p, pd );
				p.ChatNotice( "Press [B] or [O] to open Buy Menu!", ZNotifyTone.Info );
			}
		}
		else if ( canJoinRound && ModeId == ZGameModeId.GangWars )
		{
			bool bloodz = PickBalancedSideA( pd, ZTeam.Bloodz, ZTeam.Groove );
			pd.Role = bloodz ? ZRole.Bloodz : ZRole.Groove;
			pd.Team = bloodz ? ZTeam.Bloodz : ZTeam.Groove;
			pd.PlayerClass = bloodz ? ZPlayerClassId.Bloodz : ZPlayerClassId.Groove;
			var p = SpawnPlayerForData( pd, bloodz ? ZSpawnKind.GangBloodz : ZSpawnKind.GangGroove, freeze: IsPlayersFrozen, fallbackKind: bloodz ? ZSpawnKind.TeamA : ZSpawnKind.TeamB );
			if ( p.IsValid() && p.Inventory.IsValid() )
			{
				p.Inventory.Give( Game.Random.FromArray( GangWarsWeapons ), 3, equip: true );
				p.Inventory.Give( "weapon_bandage_sh", 0 );
				p.Inventory.Give( "weapon_tourniquet", 0 );
				p.Inventory.Give( "weapon_fentanyl", 0 );
				SendRoleIntro( p, pd );
			}
		}
		else if ( canJoinRound && ModeId == ZGameModeId.Riot )
		{
			bool law = PickBalancedSideA( pd, ZTeam.Police, ZTeam.Rioter );
			pd.Role = law ? ZRole.Police : ZRole.Rioter;
			pd.Team = law ? ZTeam.Police : ZTeam.Rioter;
			pd.PlayerClass = law ? ZPlayerClassId.Police : ZPlayerClassId.Terrorist;
			var p = SpawnPlayerForData( pd, law ? ZSpawnKind.RiotLaw : ZSpawnKind.RiotRioter, freeze: IsPlayersFrozen, fallbackKind: law ? ZSpawnKind.TeamB : ZSpawnKind.TeamA );
			if ( p.IsValid() && p.Inventory.IsValid() )
			{
				p.Armor?.ClearAll();
				if ( law )
				{
					if ( p.Armor.IsValid() ) { p.Armor.Equip( "helmet3" ); p.Armor.Equip( "vest2" ); }
					p.Inventory.HasSling = true;
					p.Inventory.HasFlashlight = true;
					p.Inventory.Give( "weapon_hg_tonfa", 0, equip: true );
					p.Inventory.Give( "weapon_taser", 0 );
					p.Inventory.Give( "weapon_handcuffs", 0 );
					p.Inventory.Give( "weapon_handcuffs_key", 0 );
					p.Inventory.Give( "weapon_walkie_talkie", 0 );
				}
				else
				{
					if ( Game.Random.Float() < 0.4f && p.Armor.IsValid() ) p.Armor.Equip( "helmet2" );
					p.Inventory.Give( Game.Random.FromArray( RiotMelees ), 0, equip: true );
					p.Inventory.Give( Game.Random.FromArray( RiotConsumables ), 0 );
				}
				SendRoleIntro( p, pd );
			}
		}
		else if ( canJoinRound && ModeId == ZGameModeId.HL2DM )
		{
			bool rebel = PickBalancedSideA( pd, ZTeam.Rebel, ZTeam.Combine );
			pd.Role = rebel ? ZRole.Rebel : ZRole.Combine;
			pd.Team = rebel ? ZTeam.Rebel : ZTeam.Combine;
			pd.PlayerClass = rebel ? ZPlayerClassId.Rebel : ZPlayerClassId.Combine;
			var p = SpawnPlayerForData( pd, rebel ? ZSpawnKind.Hl2Rebel : ZSpawnKind.Hl2Combine, freeze: IsPlayersFrozen, fallbackKind: rebel ? ZSpawnKind.TeamA : ZSpawnKind.TeamB );
			if ( p.IsValid() && p.Inventory.IsValid() )
			{
				p.Inventory.HasSling = true;
				p.Inventory.HasFlashlight = true;
				foreach ( var w in ZClassDatabase.Get( pd.PlayerClass ).DefaultWeapons )
					p.Inventory.Give( w, 3 );
				if ( !rebel ) p.Inventory.Give( "weapon_melee", 0 );
				SelectBestSpawnSlot( p.Inventory );
				SendRoleIntro( p, pd );
			}
		}
		else if ( canJoinRound && ModeId == ZGameModeId.Defense )
		{
			pd.Role = ZRole.Defender;
			pd.Team = ZTeam.Rebel;
			pd.PlayerClass = ZPlayerClassId.NationalGuard;
			pd.SubClass = "Soldier";
			_playerSubClasses[pd.GameObject.Id] = "Soldier";
			var p = SpawnPlayerForData( pd, ZSpawnKind.DefensePlayer, freeze: IsPlayersFrozen, fallbackKind: ZSpawnKind.TeamA );
			if ( p.IsValid() )
			{
				EquipDefenseDefender( p, pd, "Soldier" );
				SendRoleIntro( p, pd );
			}
		}
		else if ( canJoinRound && ModeId == ZGameModeId.CrisisResponse )
		{
			int swatCount = ZPlayerData.All().Count( x => !x.IsSpectator && x != pd && x.Team == ZTeam.Police );
			int suspectCount = ZPlayerData.All().Count( x => !x.IsSpectator && x != pd && x.Team == ZTeam.Terrorist );
			int totalWithJoiner = swatCount + suspectCount + 1;
			int desiredSwat = totalWithJoiner <= 1 ? 0 : Math.Clamp( (int)MathF.Round( totalWithJoiner * 0.38f ), 1, Math.Min( 6, totalWithJoiner - 1 ) );
			bool joinSwat = swatCount < desiredSwat;
			if ( joinSwat )
			{
				pd.Role = ZRole.SWAT;
				pd.Team = ZTeam.Police;
				pd.PlayerClass = ZPlayerClassId.SWAT;
				if ( !_crisisSwatSpawned && suspectCount > 0 )
				{
					pd.IsAlive = false;
					SpawnSpectator( channel );
				}
				else
				{
					var p = SpawnPlayerForData( pd, ZSpawnKind.CrisisSwat, freeze: IsPlayersFrozen, fallbackKind: ZSpawnKind.TeamB );
					if ( p.IsValid() )
					{
						EquipCrisisSwat( p, pd, "" );
						SendRoleIntro( p, pd );
					}
				}
			}
			else
			{
				pd.Role = ZRole.Terrorist;
				pd.Team = ZTeam.Terrorist;
				pd.PlayerClass = ZPlayerClassId.Terrorist;
				var p = SpawnPlayerForData( pd, ZSpawnKind.CrisisSuspect, freeze: IsPlayersFrozen, fallbackKind: ZSpawnKind.TeamA );
				if ( p.IsValid() && p.Inventory.IsValid() )
				{
					p.Armor?.ClearAll();
					p.Inventory.Give( Game.Random.FromArray( CrisisSuspectPistols ), 3, equip: true );
					p.Inventory.Give( "weapon_sogknife", 0 );
					p.Inventory.Give( "weapon_hammer", 0 );
					p.Inventory.Give( "weapon_ducttape", 0 );
					p.Inventory.Give( "weapon_bandage_sh", 0 );
					p.Inventory.Give( "weapon_painkillers", 0 );
					p.Inventory.Give( "weapon_bigconsumable", 0 );
					SendRoleIntro( p, pd );
				}
			}
		}
		else
		{
			SpawnSpectator( channel );
		}
	}

	private void Server_OnDisconnected( Connection channel )
	{
		if ( !Networking.IsHost ) return;
		bool removedRtvCaller = false;
		bool removedRtvBallot = false;
		if ( channel is not null )
		{
			foreach ( var old in Scene.GetAllComponents<ZSpectator>().Where( s => s.IsValid() && s.Network.Owner == channel ).ToArray() )
				old.GameObject.Destroy();
			removedRtvCaller = _rtvCallers.Remove( channel.Id );
			removedRtvBallot = _rtvBallots.Remove( channel.Id );
			_rtvCooldown.Remove( channel.Id );
			_coopPossessions.Remove( channel.Id );
			_debugBallisticsWatchers.Remove( channel.Id );
		}
		var pd = ZPlayerData.For( channel );
		if ( pd.IsValid() )
		{
			_managedPlayers.Remove( pd );
			if ( pd.ActivePlayer.IsValid() ) pd.ActivePlayer.GameObject.Destroy();
			pd.GameObject.Destroy();
		}

		// Re-evaluate RTV tally & threshold immediately on disconnect (sv_rtv.lua:554-564)
		int humans = Math.Max( 1, ZPlayerData.All().Count( p => !p.IsBot && p != pd ) );
		if ( RtvActive )
		{
			if ( removedRtvBallot ) RebuildRtvVoteCounts();
			RtvRequiredCount = humans;
		}
		else if ( !_rtvQueuedForNextRound && _rtvCallers.Count > 0 )
		{
			int req = Math.Max( 1, (int)MathF.Ceiling( humans / 2f ) );
			RtvVotersCount = _rtvCallers.Count;
			RtvRequiredCount = req;
			if ( _rtvCallers.Count >= req )
				TriggerOrQueueRtv();
		}
		else if ( removedRtvCaller )
		{
			RtvVotersCount = _rtvCallers.Count;
			RtvRequiredCount = Math.Max( 1, (int)MathF.Ceiling( humans / 2f ) );
		}

		TickBotBackfill( immediate: true, excludingPd: pd );
	}

	private void TickBotBackfill( bool immediate = false, bool forNewRound = false, ZPlayerData excludingPd = null )
	{
		if ( !Networking.IsHost || !IsValid || _initialMapBootInFlight || _sceneChangeInFlight || ZMapLoader.IsLoadingMap || State == ZRoundState.MapVote ) return;
		if ( !immediate && !forNewRound && Time.Now < _nextBackfillTick ) return;
		_nextBackfillTick = Time.Now + 1.0f;

		int realHumans = 0;
		int activeNonSpec = 0;
		int autoBotsCount = 0;
		var list = ZPlayerData.All();
		for ( int i = 0; i < list.Count; i++ )
		{
			var p = list[i];
			if ( !p.IsValid() || p == excludingPd ) continue;
			if ( !p.IsBot ) realHumans++;
			else if ( !_manualBotIds.Contains( p.GameObject.Id ) ) autoBotsCount++;
			if ( !p.IsSpectator ) activeNonSpec++;
		}

		// Empty dedicated server sleep: avoid burning CPU with 0 humans; despawn auto-bots 30s after last human leaves
		if ( Application.IsDedicatedServer && ZConVars.BotSleepEmpty && realHumans == 0 )
		{
			if ( _emptyServerSince <= 0f )
				_emptyServerSince = Time.Now;

			if ( autoBotsCount > 0 && Time.Now - _emptyServerSince >= 30f )
			{
				var toRemove = ZPlayerData.All()
					.Where( p => p.IsValid() && p.IsBot && !_manualBotIds.Contains( p.GameObject.Id ) )
					.ToArray();
				for ( int i = 0; i < toRemove.Length; i++ )
					RemoveBot( toRemove[i] );
				if ( State != ZRoundState.Waiting )
					EnterWaitingState();
			}
			return;
		}

		_emptyServerSince = 0f;

		// Pause auto-backfill inside Sandbox so bots are only spawned manually (+1/+4 / zcity_addbot)
		if ( ModeId == ZGameModeId.Sandbox ) return;

		int targetQuota = Math.Clamp( ZConVars.AutoBots, 0, 20 );
		if ( targetQuota <= 0 ) return;

		if ( activeNonSpec < targetQuota )
		{
			int need = Math.Min( targetQuota - activeNonSpec, 24 - list.Count );
			if ( need > 0 )
				SpawnBots( need, isAutoManaged: true );
			return;
		}

		if ( activeNonSpec > targetQuota )
		{
			bool canRemoveLive = forNewRound || State is ZRoundState.Waiting or ZRoundState.RoundEnd || ModeId == ZGameModeId.Sandbox;
			int excess = activeNonSpec - targetQuota;
			for ( int i = 0; i < excess; i++ )
			{
				var victim = SelectBotToKickForBalance( autoOnly: true, deadOnly: !canRemoveLive );
				if ( !victim.IsValid() ) break;
				RemoveBot( victim );
			}
		}
	}

	private static string PickUniqueBotNickname()
	{
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var all = ZPlayerData.All();
		for ( int i = 0; i < all.Count; i++ )
		{
			var d = all[i];
			if ( d.IsValid() && !string.IsNullOrWhiteSpace( d.DisplayName ) )
				used.Add( d.DisplayName );
		}
		int start = Game.Random.Int( 0, BotNicknamePool.Length - 1 );
		for ( int i = 0; i < BotNicknamePool.Length; i++ )
		{
			var cand = BotNicknamePool[(start + i) % BotNicknamePool.Length];
			if ( !used.Contains( cand ) ) return cand;
		}
		return $"{BotNicknamePool[start]}_{Game.Random.Int( 10, 99 )}";
	}

	private static void ApplyRandomBotAppearance( ZPlayerData pd, string rpName )
	{
		var models = ZGModCatalog.CitizenModels;
		if ( models is not { Length: > 0 } )
		{
			pd.RpName = rpName;
			pd.OutfitId = ZAppearanceDatabase.RandomCivilian().Id;
			pd.PreferredOutfit = pd.OutfitId;
			return;
		}

		var cm = models[Game.Random.Int( 0, models.Length - 1 )];
		pd.CitizenModelKey = cm.Key;
		pd.RpName = ZAppearanceDatabase.RandomRpName( cm.IsFemale );
		var clothes = cm.IsFemale ? ZGModCatalog.ClothesKeysFemale : ZGModCatalog.ClothesKeysMale;
		if ( clothes is { Length: > 0 } )
		{
			pd.JacketKey = clothes[Game.Random.Int( 0, clothes.Length - 1 )];
			pd.PantsKey = clothes[Game.Random.Int( 0, clothes.Length - 1 )];
			pd.BootsKey = clothes[Game.Random.Int( 0, clothes.Length - 1 )];
		}
		pd.FacemapIndex = Game.Random.Int( 0, Math.Max( 0, cm.FaceCount ) );
		pd.GloveIndex = Game.Random.Float() < 0.25f && ZGModCatalog.GloveNames is { Length: > 0 }
			? Game.Random.Int( 0, ZGModCatalog.GloveNames.Length - 1 )
			: 0;

		var hats = new List<string>();
		var faces = new List<string>();
		var bodies = new List<string>();
		foreach ( var kv in ZGModCatalog.Accessories )
		{
			var a = kv.Value;
			if ( a is null || a.DisallowInEditor ) continue;
			if ( a.Placement is "head" or "ears" ) hats.Add( a.Id );
			else if ( a.Placement == "face" ) faces.Add( a.Id );
			else if ( a.Placement is "torso" or "spine" ) bodies.Add( a.Id );
		}
		pd.HatAccessory = Game.Random.Float() < 0.45f && hats.Count > 0 ? hats[Game.Random.Int( 0, hats.Count - 1 )] : "";
		pd.FaceAccessory = Game.Random.Float() < 0.25f && faces.Count > 0 ? faces[Game.Random.Int( 0, faces.Count - 1 )] : "";
		pd.BodyAccessory = Game.Random.Float() < 0.25f && bodies.Count > 0 ? bodies[Game.Random.Int( 0, bodies.Count - 1 )] : "";

		(float r, float g, float b)[] palette =
		[
			(0.72f, 0.14f, 0.14f), (0.86f, 0.86f, 0.84f), (0.24f, 0.26f, 0.30f),
			(0.32f, 0.44f, 0.24f), (0.18f, 0.34f, 0.64f), (0.22f, 0.62f, 0.72f),
			(0.80f, 0.56f, 0.18f), (0.68f, 0.58f, 0.42f), (0.18f, 0.46f, 0.32f),
			(0.54f, 0.30f, 0.68f)
		];
		var col = palette[Game.Random.Int( 0, palette.Length - 1 )];
		pd.SetPlayerColor( col.r, col.g, col.b );
		pd.NameColor = new ColorHsv( Game.Random.Float( 0f, 360f ), Game.Random.Float( 0.28f, 0.55f ), Game.Random.Float( 0.78f, 0.94f ) ).ToColor();
		pd.OutfitId = ZAppearanceDatabase.RandomCivilian().Id;
		pd.PreferredOutfit = pd.OutfitId;
	}

	public void SpawnBots( int count, bool isAutoManaged = false )
	{
		if ( !Networking.IsHost ) return;
		for ( int i = 0; i < count; i++ )
		{
			if ( ZPlayerData.All().Count() >= 24 ) break;
			int botId = _nextBotId++;
			string nick = PickUniqueBotNickname();
			var rpFallback = ZAppearanceDatabase.RandomRpName();
			var go = new GameObject( true, $"BotData_{botId}" );
			var pd = go.AddComponent<ZPlayerData>();
			pd.IsBot = true;
			pd.BotId = botId;
			pd.DisplayName = nick;
			ApplyRandomBotAppearance( pd, rpFallback );

			// Deterministic skill tier aligned with ZBotController's BotId hash
			int tierRoll = Math.Abs( botId * 31 + 7 ) % 100;
			if ( tierRoll < 25 )
			{
				pd.Experience = Game.Random.Int( 40, 260 );
				pd.Skill = Game.Random.Float( 0.4f, 1.4f );
				pd.Karma = Game.Random.Float( 94f, 102f );
			}
			else if ( tierRoll < 75 )
			{
				pd.Experience = Game.Random.Int( 350, 1400 );
				pd.Skill = Game.Random.Float( 1.6f, 3.8f );
				pd.Karma = Game.Random.Float( 96f, 108f );
			}
			else
			{
				pd.Experience = Game.Random.Int( 1800, 4800 );
				pd.Skill = Game.Random.Float( 4.2f, 8.5f );
				pd.Karma = Game.Random.Float( 98f, 114f );
			}

			go.NetworkSpawn( true, null );
			_managedPlayers.Add( pd );
			if ( !isAutoManaged )
				_manualBotIds.Add( pd.GameObject.Id );

			if ( ModeId == ZGameModeId.Sandbox && ZConVars.AdminToolsEnabled )
			{
				pd.Role = ZRole.Sandbox;
				pd.Team = ZTeam.Neutral;
				pd.PlayerClass = ZPlayerClassId.Default;
				pd.Money = 99999;
				var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
				GiveSandboxLoadout( p, isBot: true );
			}
			else if ( State == ZRoundState.Waiting )
			{
				SpawnWaitingPlayer( pd );
			}
		}
	}

	public void RemoveBot( ZPlayerData bot )
	{
		if ( !Networking.IsHost || !bot.IsValid() || !bot.IsBot ) return;
		_managedPlayers.Remove( bot );
		_manualBotIds.Remove( bot.GameObject.Id );
		_botChatCooldown.Remove( bot.GameObject.Id );
		if ( bot.ActivePlayer.IsValid() )
		{
			ZBombEntity.ReleaseBotCarrier( bot.ActivePlayer );
			bot.ActivePlayer.GameObject.Destroy();
		}
		bot.GameObject.Destroy();
	}

	public void KickAllBots()
	{
		if ( !Networking.IsHost ) return;
		_manualBotIds.Clear();
		_botChatCooldown.Clear();
		foreach ( var b in ZPlayerData.All().Where( p => p.IsBot ).ToArray() )
			RemoveBot( b );
	}

	private void SpawnSpectator( Connection conn )
	{
		if ( conn is null ) return;
		foreach ( var old in Scene.GetAllComponents<ZSpectator>().Where( s => s.Network.Owner == conn ).ToArray() )
			old.GameObject.Destroy();
		var go = new GameObject( true, $"Spectator_{conn.DisplayName}" );
		go.WorldPosition = ZoneCenter != Vector3.Zero ? ZoneCenter + Vector3.Up * 180f : new Vector3( 0, -450, 220 );
		go.WorldRotation = new Angles( 18, 90, 0 ).ToRotation();
		go.AddComponent<ZSpectator>();
		go.NetworkSpawn( conn );
	}
	private void DestroyAllFearStalkers( bool forceScan = false )
	{
		if ( !Networking.IsHost || !Scene.IsValid() ) return;
		if ( !forceScan && !_hasActiveFearStalker ) return;
		_hasActiveFearStalker = false;
		foreach ( var fs in Scene.GetAllComponents<ZFearStalker>().ToArray() )
		{
			if ( fs.IsValid() && fs.GameObject.IsValid() )
				fs.GameObject.Destroy();
		}
	}

	private void TickStateMachine()
	{
		if ( _hasActiveFearStalker && (!IsFearMode || State != ZRoundState.Active) )
			DestroyAllFearStalkers();

		switch ( State )
		{
			case ZRoundState.Waiting:
			{
				int activePlayers = CountActiveNonSpectators();
				if ( activePlayers >= MinPlayersToStart )
				{
					_lastWaitingBannerCount = -1;
					if ( RoundCount == 0 || !string.Equals( _rotationMapName, CurrentMapName, StringComparison.OrdinalIgnoreCase ) )
						InitializeInitialRotation();
					BeginPreparing( forceFreshMatch: true );
				}
				else if ( activePlayers != _lastWaitingBannerCount || string.IsNullOrEmpty( StatusBanner ) )
				{
					_lastWaitingBannerCount = activePlayers;
					StatusBanner = $"Waiting for players ({activePlayers}/{MinPlayersToStart} needed to start round)";
				}
				break;
			}

			case ZRoundState.Preparing:
				if ( Time.Now >= StateEndTime )
					BeginActive();
				break;

			case ZRoundState.Active:
				TickActiveMode();
				if ( ModeId != ZGameModeId.Sandbox && Time.Now >= StateEndTime )
				{
					bool bombTicking = false;
					if ( ModeId == ZGameModeId.CStrike )
					{
						foreach ( var b in Scene.GetAllComponents<ZBombEntity>() )
						{
							if ( b.IsValid() && b.IsPlanted ) { bombTicking = true; break; }
						}
					}
					if ( !bombTicking ) EndRoundByTimeout();
				}
				break;

			case ZRoundState.RoundEnd:
				if ( Time.Now >= StateEndTime )
				{
					bool midCStrike = ModeId == ZGameModeId.CStrike && CStrikeRoundIndex > 0 && CStrikeRoundIndex < 5;
					bool autoRtv = RoundCount > 15 && ModeId != ZGameModeId.Sandbox && !midCStrike;
					if ( _rtvQueuedForNextRound || autoRtv )
					{
						_rtvQueuedForNextRound = false;
						StartRtv( 20f );
						break;
					}
					int activePlayers = CountActiveNonSpectators();
					if ( !midCStrike && ModeId != ZGameModeId.Sandbox && activePlayers < MinPlayersToStart )
					{
						EnterWaitingState();
						break;
					}
					if ( !midCStrike )
					{
						_manualNextModeOverride = false;
						ModeId = NextModeId;
						HomicideSubMode = _nextHomicideSubMode;
						DefenseSubMode = _nextDefenseSubMode;
					}
					BeginPreparing();
				}
				break;

			case ZRoundState.MapVote:
				// Held in MapVote while TickRtv() drives the map vote and transitions to the winning map;
				// recover automatically if vote/load finished or failed without leaving MapVote.
				if ( !RtvActive && !ZMapLoader.IsLoadingMap && !_mapLoadRecoveryInFlight && _rtvLoadAt <= 0f )
				{
					_manualNextModeOverride = false;
					ModeId = NextModeId;
					HomicideSubMode = _nextHomicideSubMode;
					DefenseSubMode = _nextDefenseSubMode;
					BeginPreparing( forceFreshMatch: true );
				}
				break;
		}
	}

	private ZPlayer SpawnWaitingPlayer( ZPlayerData pd )
	{
		if ( !Networking.IsHost || !pd.IsValid() || pd.IsSpectator ) return null;
		pd.Role = ZRole.Innocent;
		pd.Team = ZTeam.Neutral;
		pd.PlayerClass = ZPlayerClassId.Default;
		pd.Profession = ZProfession.Civilian;
		pd.TraitorSubRole = ZTraitorSubRole.Standard;
		pd.SubClass = "";
		pd.Money = 0;
		var p = SpawnPlayerForData( pd, ZSpawnKind.Player, freeze: false );
		if ( p.IsValid() )
		{
			p.Armor?.ClearAll();
			p.Inventory?.ResetWithHands();
		}
		return p;
	}

	private void SendRoleIntro( ZPlayer p, ZPlayerData pd, string words = "" )
	{
		if ( !Networking.IsHost || !p.IsValid() || !pd.IsValid() || pd.IsBot ) return;
		int csRound = ModeId == ZGameModeId.CStrike ? Math.Max( 1, CStrikeRoundIndex ) : 0;
		p.ShowRoleIntroRpc(
			(int)pd.Role,
			(int)pd.TraitorSubRole,
			(int)pd.Profession,
			words ?? "",
			(int)ModeId,
			(int)HomicideSubMode,
			(int)DefenseSubMode,
			(int)pd.Team,
			csRound );
	}

	public void EnterWaitingState()
	{
		if ( !Networking.IsHost ) return;
		BroadcastRoundTransitionRpc( clearNotify: true, clearIntro: true );
		CleanupRoundEntities();
		_harmDone.Clear();
		_karmaLost.Clear();
		_dmTotalHarm.Clear();
		_playerSubClasses.Clear();
		PoliceSpawned = SwatSpawned = false;
		_spawnedPoliceCount = 0;
		_crisisSwatSpawnAt = 0f;
		CrisisSwatSpawnAt = 0f;
		_crisisSwatSpawned = false;
		_policeAt = _swatAt = _nextLootTick = _nextLootPropTick = _nextFearEvent = _nextFearStuffTick = _nextSniperTick = _nextWaveAt = 0f;
		NextWaveAt = 0f;
		WaveNumber = 0;
		DmZoneActive = false;
		_dmZoneAnnounced = false;
		WinnerTitle = WinnerSubtitle = "";
		StateEndTime = RoundStartTime = AttackUnlockTime = BuyEndTime = BuyTimeRemaining = 0f;
		State = ZRoundState.Waiting;
		TimeOfDay = ZTimeOfDay.OvercastDay;
		AmbientTemperature = 16f;

		var cachedSpawns = GetCachedActiveSpawns();
		Vector3 sumSp = Vector3.Zero;
		for ( int i = 0; i < cachedSpawns.Count; i++ ) sumSp += cachedSpawns[i].WorldPosition;
		ZoneCenter = cachedSpawns.Count > 0 ? sumSp / cachedSpawns.Count : Vector3.Zero;

		int activePlayers = CountActiveNonSpectators();
		_lastWaitingBannerCount = activePlayers;
		StatusBanner = $"Waiting for players ({activePlayers}/{MinPlayersToStart} needed to start round)";
		FillNonSpectatorPlayers( _tickAllPlayers );
		for ( int i = 0; i < _tickAllPlayers.Count; i++ )
			SpawnWaitingPlayer( _tickAllPlayers[i] );
	}

	private void SnapshotCStrikeSurvivors()
	{
		_cstrikeCarryover.Clear();
		if ( ModeId != ZGameModeId.CStrike ) return;
		foreach ( var pd in ZPlayerData.All().Where( p => !p.IsSpectator && p.IsAlive && p.ActivePlayer.IsValid() && p.ActivePlayer.Organism is { Alive: true } ) )
		{
			var p = pd.ActivePlayer;
			var carry = new CStrikeCarryover();
			if ( p.Inventory.IsValid() )
			{
				carry.HasSling = p.Inventory.HasSling;
				carry.HasFlashlight = p.Inventory.HasFlashlight;
				foreach ( var it in p.Inventory.Items )
				{
					if ( it is null || it.WeaponId == "weapon_hands_sh" ) continue;
					try
					{
						var clone = Json.Deserialize<ZWeaponItem>( Json.Serialize( it ) );
						if ( clone is not null ) carry.Items.Add( clone );
					}
					catch { }
				}
				foreach ( var kv in p.Inventory.Ammo )
					carry.Ammo[kv.Key] = kv.Value;
			}
			if ( p.Armor.IsValid() )
			{
				if ( !string.IsNullOrEmpty( p.Armor.HeadId ) ) carry.Armors.Add( (p.Armor.HeadId, p.Armor.HeadDur) );
				if ( !string.IsNullOrEmpty( p.Armor.FaceId ) ) carry.Armors.Add( (p.Armor.FaceId, p.Armor.FaceDur) );
				if ( !string.IsNullOrEmpty( p.Armor.EyesId ) ) carry.Armors.Add( (p.Armor.EyesId, p.Armor.EyesDur) );
				if ( !string.IsNullOrEmpty( p.Armor.EarsId ) ) carry.Armors.Add( (p.Armor.EarsId, p.Armor.EarsDur) );
				if ( !string.IsNullOrEmpty( p.Armor.TorsoId ) ) carry.Armors.Add( (p.Armor.TorsoId, p.Armor.TorsoDur) );
				if ( !string.IsNullOrEmpty( p.Armor.BackpackId ) ) carry.Armors.Add( (p.Armor.BackpackId, p.Armor.BackpackDur) );
			}
			_cstrikeCarryover[pd.GameObject.Id] = carry;
		}
	}

	private float ComputeDmZoneStartRadius( Vector3 center, List<ZSpawnPoint> allSpawns )
	{
		var cFlat = center.WithZ( 0f );
		float maxGeoDist = 0f;
		float maxSpawnOrPlayerDist = 0f;

		void CheckCorner( float x, float y )
		{
			float d = new Vector3( x, y, 0f ).Distance( cFlat );
			if ( float.IsFinite( d ) && d <= 28000f && d > maxGeoDist )
				maxGeoDist = d;
		}

		void AccumulateBBoxHoriz( BBox b )
		{
			if ( !float.IsFinite( b.Mins.x ) || !float.IsFinite( b.Mins.y ) || !float.IsFinite( b.Mins.z )
				|| !float.IsFinite( b.Maxs.x ) || !float.IsFinite( b.Maxs.y ) || !float.IsFinite( b.Maxs.z ) )
				return;
			if ( b.Size.LengthSquared < 64f ) return;
			if ( b.Size.x > 48000f || b.Size.y > 48000f ) return;

			CheckCorner( b.Mins.x, b.Mins.y );
			CheckCorner( b.Mins.x, b.Maxs.y );
			CheckCorner( b.Maxs.x, b.Mins.y );
			CheckCorner( b.Maxs.x, b.Maxs.y );
		}

		foreach ( var mi in Scene.GetAllComponents<MapInstance>() )
		{
			if ( mi.IsValid() && mi.IsLoaded )
				AccumulateBBoxHoriz( mi.Bounds );
		}

		foreach ( var col in Scene.GetAllComponents<Collider>() )
		{
			if ( !col.IsValid() || !col.Active || col.IsTrigger ) continue;
			var go = col.GameObject;
			if ( !go.IsValid() ) continue;
			if ( go.Tags.Has( "player" ) || go.Tags.Has( "ragdoll" ) || go.Tags.Has( "corpse" )
				|| go.Tags.Has( "pickup" ) || go.Tags.Has( "weapon" ) || go.Tags.Has( "effect" ) )
				continue;
			if ( go.GetComponentInParent<ZPlayer>() is not null
				|| go.GetComponentInParent<ZPlayerData>() is not null
				|| go.GetComponentInParent<ZWorldPickup>() is not null
				|| go.GetComponentInParent<ZCorpse>() is not null )
				continue;
			AccumulateBBoxHoriz( col.GetWorldBounds() );
		}

		if ( allSpawns is not null )
		{
			for ( int i = 0; i < allSpawns.Count; i++ )
			{
				var sp = allSpawns[i];
				if ( !sp.IsValid() ) continue;
				float d = sp.WorldPosition.WithZ( 0f ).Distance( cFlat );
				if ( float.IsFinite( d ) && d > maxSpawnOrPlayerDist ) maxSpawnOrPlayerDist = d;
			}
		}

		foreach ( var sp in Scene.GetAllComponents<SpawnPoint>() )
		{
			if ( !sp.IsValid() || !sp.Active ) continue;
			float d = sp.WorldPosition.WithZ( 0f ).Distance( cFlat );
			if ( float.IsFinite( d ) && d > maxSpawnOrPlayerDist ) maxSpawnOrPlayerDist = d;
		}

		foreach ( var p in Scene.GetAllComponents<ZPlayer>() )
		{
			if ( !p.IsValid() ) continue;
			float d = p.WorldPosition.WithZ( 0f ).Distance( cFlat );
			if ( float.IsFinite( d ) && d > maxSpawnOrPlayerDist ) maxSpawnOrPlayerDist = d;
		}

		float geoExtent = MathF.Min( maxGeoDist, 22000f );
		float baseExtent = MathF.Max( maxSpawnOrPlayerDist, geoExtent );
		float margin = MathF.Max( 640f, baseExtent * 0.20f );
		return MathF.Max( 1800f, MathF.Max( baseExtent + margin, maxSpawnOrPlayerDist + 800f ) );
	}

	public void BeginPreparing( bool forceFreshMatch = false )
	{
		if ( !Networking.IsHost ) return;
		if ( !ZConVars.AdminToolsEnabled && ModeId == ZGameModeId.Sandbox )
			InitializeInitialRotation();
		TickBotBackfill( immediate: true, forNewRound: true );
		if ( !forceFreshMatch && ModeId != ZGameModeId.Sandbox && ZPlayerData.All().Count( p => !p.IsSpectator ) < MinPlayersToStart )
		{
			EnterWaitingState();
			return;
		}
		if ( !string.Equals( _rotationMapName, CurrentMapName, StringComparison.OrdinalIgnoreCase ) )
		{
			_rotationMapName = CurrentMapName ?? "";
			_rotationQueue.Clear();
		}

		bool continuingCStrike = !forceFreshMatch && ModeId == ZGameModeId.CStrike && _lastSetupMode == ZGameModeId.CStrike && CStrikeRoundIndex > 0 && CStrikeRoundIndex < 5;
		if ( continuingCStrike )
		{
			if ( _cstrikeCarryover.Count == 0 ) SnapshotCStrikeSurvivors();
			CStrikeRoundIndex++;
		}
		else
		{
			_cstrikeCarryover.Clear();
			_cstrikeWinsT = 0;
			_cstrikeWinsCT = 0;
			CStrikeRoundIndex = ModeId == ZGameModeId.CStrike ? 1 : 0;
			_recentModes.Add( ModeId );
			if ( _recentModes.Count > 16 ) _recentModes.RemoveAt( 0 );
		}

		BroadcastRoundTransitionRpc( clearNotify: true, clearIntro: true );
		CleanupRoundEntities();
		_harmDone.Clear();
		_karmaLost.Clear();
		_dmTotalHarm.Clear();
		_playerSubClasses.Clear();
		PoliceSpawned = SwatSpawned = false;
		_spawnedPoliceCount = 0;
		_crisisSwatSpawnAt = 0f;
		CrisisSwatSpawnAt = 0f;
		_crisisSwatSpawned = false;
		_policeAt = _swatAt = _nextLootTick = _nextLootPropTick = _nextFearEvent = _nextFearStuffTick = _nextSniperTick = _nextWaveAt = 0f;
		NextWaveAt = 0f;
		WaveNumber = 0;
		CommanderPoints = 250;
		WinnerTitle = WinnerSubtitle = StatusBanner = "";
		State = ZRoundState.Preparing;
		RoundCount++;

		// Round-start KarmaGain streak & Guilt reset for ALL players including spectators/dead (sv_guilt.lua:372-385)
		foreach ( var pd in ZPlayerData.All() )
			pd.UpdateRoundKarmaGain();

		float prep = ModeId switch
		{
			ZGameModeId.Sandbox => 0f,
			ZGameModeId.TDM => 20f,
			ZGameModeId.CStrike => 20f,
			ZGameModeId.CrisisResponse => 12f,
			ZGameModeId.Defense => 30f,
			ZGameModeId.DM or ZGameModeId.Superfighters => 5f,
			_ => 6f
		};
		StateEndTime = Time.Now + prep;
		BuyEndTime = ModeId is ZGameModeId.TDM or ZGameModeId.CStrike ? Time.Now + prep + 40f : 0f;
		BuyTimeRemaining = ModeId is ZGameModeId.TDM or ZGameModeId.CStrike ? prep + 40f : 0f;
		bool isFear = ModeId == ZGameModeId.HomicideFear || (ModeId == ZGameModeId.Homicide && HomicideSubMode == ZHomicideSubMode.Fear);
		TimeOfDay = isFear ? ZTimeOfDay.DarkFog
			: ModeId == ZGameModeId.Pathowogen ? ZTimeOfDay.Night
			: ModeId == ZGameModeId.CrisisResponse ? ZTimeOfDay.Dusk
			: ZTimeOfDay.OvercastDay;
		AmbientTemperature = isFear ? 4f : 16f;

		// Compute average zone center & map spread from player spawn points (fallback to all spawns)
		var spawns = GetCachedActiveSpawns();
		var playerSpawns = spawns.Where( s => s.Kind is ZSpawnKind.Player or ZSpawnKind.TeamA or ZSpawnKind.TeamB or ZSpawnKind.RiotLaw or ZSpawnKind.RiotRioter or ZSpawnKind.GangBloodz or ZSpawnKind.GangGroove or ZSpawnKind.Hl2Rebel or ZSpawnKind.Hl2Combine ).ToList();
		var refSpawns = playerSpawns.Count > 0 ? playerSpawns : spawns;
		Vector3 spawnSum = Vector3.Zero;
		for ( int i = 0; i < refSpawns.Count; i++ ) spawnSum += refSpawns[i].WorldPosition;
		if ( refSpawns.Count > 0 )
		{
			ZoneCenter = spawnSum / refSpawns.Count;
		}
		else
		{
			var loadedMi = Scene.GetAllComponents<MapInstance>()
				.FirstOrDefault( m => m.IsValid() && m.IsLoaded && m.Bounds.Size.LengthSquared > 64f );
			ZoneCenter = loadedMi.IsValid() ? loadedMi.Bounds.Center : Vector3.Zero;
		}
		float maxSpawnSpread = 0f;
		if ( refSpawns.Count > 0 )
		{
			var zcFlat = ZoneCenter.WithZ( 0 );
			for ( int i = 0; i < refSpawns.Count; i++ )
			{
				float d = refSpawns[i].WorldPosition.WithZ( 0 ).Distance( zcFlat );
				if ( d > maxSpawnSpread ) maxSpawnSpread = d;
			}
		}
		else
		{
			maxSpawnSpread = 700f;
		}
		_mapPlayRadius = MathF.Max( 860f, maxSpawnSpread + 180f );
		DmZoneStartRadius = ComputeDmZoneStartRadius( ZoneCenter, spawns );
		DmZoneActive = false;
		_dmZoneAnnounced = false;
		ZoneRadius = ModeId == ZGameModeId.DM ? DmZoneStartRadius : MathF.Max( 1800f, maxSpawnSpread + 320f );

		// Spawn loot for mode
		ZLootSpawner.ClearAndSpawn( Scene, ModeId, HomicideSubMode );

		// Assign roles & spawn all participating players
		SetupModeRolesAndSpawn();
		_lastSetupMode = ModeId;

		// For DM, ensure starting radius strictly covers the entire map, all spawns, and all spawned players
		if ( ModeId == ZGameModeId.DM )
		{
			if ( refSpawns.Count == 0 )
			{
				var dmPlayers = Scene.GetAllComponents<ZPlayer>().Where( p => p.IsValid() ).ToList();
				if ( dmPlayers.Count > 0 )
				{
					Vector3 pSum = Vector3.Zero;
					for ( int i = 0; i < dmPlayers.Count; i++ ) pSum += dmPlayers[i].WorldPosition;
					ZoneCenter = pSum / dmPlayers.Count;
				}
			}
			DmZoneStartRadius = ComputeDmZoneStartRadius( ZoneCenter, spawns );
			ZoneRadius = DmZoneStartRadius;
		}

		// Sandbox enters Active immediately with zero weapon lock or countdown delay
		if ( ModeId == ZGameModeId.Sandbox )
		{
			BeginActive();
		}
	}

	public void BeginActive()
	{
		if ( !Networking.IsHost ) return;
		State = ZRoundState.Active;
		RoundStartTime = Time.Now;
		float duration = ModeId switch
		{
			ZGameModeId.Sandbox => 999999f,
			ZGameModeId.Homicide => 600f,
			ZGameModeId.HomicideFear => 300f,
			ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.HL2DM => 240f,
			ZGameModeId.GangWars => 180f,
			ZGameModeId.Riot => 200f,
			ZGameModeId.CrisisResponse => 1200f,
			ZGameModeId.Defense => DefenseSubMode == ZDefenseSubMode.Extended ? 1800f : 900f,
			ZGameModeId.Coop => 9000f,
			ZGameModeId.Pathowogen => 300f,
			ZGameModeId.ScugArena => 300f,
			_ => 180f
		};
		StateEndTime = Time.Now + duration;
		_nextLootPropTick = Time.Now + ZLootSpawner.PeriodicLootPropInterval;
		AttackUnlockTime = Time.Now + (ModeId is ZGameModeId.ScugArena or ZGameModeId.DM ? 20f : ModeId == ZGameModeId.Superfighters ? 4f : 0f);
		if ( ModeId == ZGameModeId.DM )
		{
			var zcFlat = ZoneCenter.WithZ( 0f );
			foreach ( var p in Scene.GetAllComponents<ZPlayer>() )
			{
				if ( !p.IsValid() || !p.Organism.IsValid() || !p.Organism.Alive ) continue;
				float req = p.WorldPosition.WithZ( 0f ).Distance( zcFlat ) + 800f;
				if ( float.IsFinite( req ) && req > DmZoneStartRadius )
					DmZoneStartRadius = req;
			}
			DmZoneActive = true;
			_dmZoneAnnounced = false;
			ZoneRadius = DmZoneStartRadius;
		}
		else
		{
			DmZoneActive = false;
		}
		BuyEndTime = Time.Now + (ModeId is ZGameModeId.TDM or ZGameModeId.CStrike ? 40f : 0f);
		BuyTimeRemaining = ModeId is ZGameModeId.TDM or ZGameModeId.CStrike ? 40f : 0f;

		foreach ( var ply in Scene.GetAllComponents<ZPlayer>() )
			ply.IsFrozen = false;

		_swatAt = 0f;
		if ( ModeId == ZGameModeId.Homicide && HomicideSubMode != ZHomicideSubMode.WildWest && HomicideSubMode != ZHomicideSubMode.Fear )
		{
			int playerCount = Math.Max( 1, ZPlayerData.All().Count( p => !p.IsSpectator ) );
			float baseT = HomicideSubMode == ZHomicideSubMode.GunFreeZone ? 120f
				: HomicideSubMode == ZHomicideSubMode.StateOfEmergency ? 250f
				: 220f;
			float scaledT = MathF.Min( baseT * (playerCount / 4f), baseT * 2.2f );
			_policeAt = Time.Now + MathF.Max( 30f, scaledT );
		}
		else if ( ModeId == ZGameModeId.GangWars )
		{
			_policeAt = Time.Now + 120f;
		}
		else
		{
			_policeAt = 0f;
		}

		if ( !IsFearMode )
		{
			DestroyAllFearStalkers();
			_nextFearEvent = 0f;
			_nextFearStuffTick = 0f;
		}
		else
		{
			if ( _nextFearEvent <= Time.Now ) _nextFearEvent = Time.Now + 18f;
			if ( _nextFearStuffTick <= Time.Now ) _nextFearStuffTick = Time.Now + 6f;
		}

		if ( ModeId == ZGameModeId.CrisisResponse && !_crisisSwatSpawned )
		{
			_crisisSwatSpawnAt = Time.Now + 90f;
			CrisisSwatSpawnAt = _crisisSwatSpawnAt;
			BroadcastAnnouncement( "CRISIS RESPONSE — SUSPECTS HAVE 90s TO BARRICADE!", ZNotifyTone.Warn );
		}
		else if ( ModeId == ZGameModeId.Defense )
		{
			SpawnNextDefenseWave( isInitial: true );
		}
		else if ( ModeId == ZGameModeId.Coop )
		{
			SpawnNextCoopWave();
		}
		else
		{
			string roundSuffix = ModeId == ZGameModeId.CStrike ? $" (ROUND {Math.Max( 1, CStrikeRoundIndex )}/5)" : "";
			BroadcastAnnouncement( $"{ZMath.GameModeFullTitle( ModeId, HomicideSubMode, DefenseSubMode )}{roundSuffix} — ROUND STARTED", ZNotifyTone.Info );
		}

		// Queue next mode from authentic Z-City weighted rotation (sv_roundsystem.lua:595-611)
		AdvanceNextRotationMode();
	}

	public void ForceEndRound( string winnerTitle, ZTeam winnerTeam )
	{
		if ( !Networking.IsHost || State == ZRoundState.RoundEnd ) return;
		if ( ModeId == ZGameModeId.CStrike && CStrikeRoundIndex > 0 && CStrikeRoundIndex < 5 )
			SnapshotCStrikeSurvivors();

		State = ZRoundState.RoundEnd;
		BuyEndTime = BuyTimeRemaining = 0f;
		BroadcastRoundTransitionRpc( clearNotify: false, clearIntro: true );
		float endDur = ModeId switch
		{
			ZGameModeId.Homicide => 7f,
			ZGameModeId.CrisisResponse => 9f,
			ZGameModeId.Pathowogen => 10f,
			_ => 8f
		};
		StateEndTime = Time.Now + endDur;
		DmZoneActive = false;
		WinnerTitle = winnerTitle;
		DestroyAllFearStalkers();

		var traitors = ZPlayerData.All().Where( p => p.Role is ZRole.Traitor or ZRole.Stalker ).ToList();
		ZPlayerData mostViolent = null;
		float mostViolentHarm = 0f;
		if ( ModeId == ZGameModeId.DM && _dmTotalHarm.Count > 0 )
		{
			foreach ( var kv in _dmTotalHarm )
			{
				if ( kv.Value > mostViolentHarm )
				{
					var cand = ZPlayerData.All().FirstOrDefault( p => p.GameObject.Id == kv.Key );
					if ( cand.IsValid() ) { mostViolent = cand; mostViolentHarm = kv.Value; }
				}
			}
		}

		if ( traitors.Count > 0 )
			WinnerSubtitle = $"Traitor: {string.Join( ", ", traitors.Select( t => $"{t.RpName} ({t.DisplayName})" ) )}";
		else if ( mostViolent.IsValid() && mostViolentHarm > 0f )
			WinnerSubtitle = $"Most Violent: {mostViolent.DisplayName} ({mostViolentHarm:F0} dmg)";
		else if ( ModeId == ZGameModeId.CStrike )
			WinnerSubtitle = $"Counter-Strike — Round {Math.Max( 1, CStrikeRoundIndex )}/5";
		else
			WinnerSubtitle = $"Mode: {ZMath.GameModeTitle( ModeId )}";

		if ( ModeId == ZGameModeId.CStrike )
		{
			if ( winnerTeam == ZTeam.Terrorist ) _cstrikeWinsT++;
			else if ( winnerTeam == ZTeam.Police ) _cstrikeWinsCT++;
		}

		var summary = new List<object>();
		foreach ( var pd in ZPlayerData.All().Where( p => !p.IsSpectator ) )
		{
			bool won = ModeId is ZGameModeId.DM or ZGameModeId.Superfighters or ZGameModeId.ScugArena
				? (pd.IsAlive && !pd.IsIncapacitated)
				: (pd.Team == winnerTeam && winnerTeam != ZTeam.None);

			if ( ModeId == ZGameModeId.DM )
			{
				if ( won )
				{
					pd.Experience += Game.Random.Int( 150, 200 );
					pd.Skill += Game.Random.Float( 0.2f, 0.3f );
				}
				if ( mostViolent == pd )
				{
					pd.Experience += Game.Random.Int( 150, 200 );
					pd.Skill += Game.Random.Float( 0.2f, 0.3f );
				}
			}
			else
			{
				pd.Experience += Game.Random.Int( 6, 18 ) + (won ? 20 : 0);
				if ( won )
				{
					pd.Skill += 0.08f;
				}
				else if ( winnerTeam != ZTeam.None )
				{
					if ( ModeId is ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.GangWars or ZGameModeId.CrisisResponse )
						pd.Skill = MathF.Max( 0f, pd.Skill - Game.Random.Float( 0.05f, 0.10f ) );
					else if ( ModeId == ZGameModeId.Homicide && pd.Role == ZRole.Traitor )
						pd.Skill = MathF.Max( 0f, pd.Skill - Game.Random.Float( 0.05f, 0.15f ) );
				}
			}

			// Authentic Counter-Strike economy (sv_cstrike.lua:268-292):
			// Win +$2500, Loss +$1750, plus +$1000 deficit compensation if losing team trails in score.
			if ( ModeId == ZGameModeId.CStrike && winnerTeam != ZTeam.None )
			{
				int reward = won ? 2500 : 1750;
				if ( !won && ((pd.Team == ZTeam.Terrorist && _cstrikeWinsT < _cstrikeWinsCT) || (pd.Team == ZTeam.Police && _cstrikeWinsCT < _cstrikeWinsT)) )
					reward += 1000;
				pd.Money = Math.Min( 16000, pd.Money + reward );
			}

			if ( !pd.IsBot )
				pd.SaveLocalExperienceRpc( pd.Experience, pd.Skill, pd.Kills, pd.Deaths, pd.Suicides );

			summary.Add( new
			{
				pd.RpName,
				pd.DisplayName,
				Role = ZMath.RoleTitle( pd.Role ),
				RoleId = (int)pd.Role,
				TeamId = (int)pd.Team,
				IsWinner = won,
				pd.IsAlive,
				pd.IsIncapacitated,
				pd.Kills,
				pd.Deaths,
				pd.IsBot,
				Cause = pd.LastDeathCause
			} );
		}
		RoundSummaryJson = Json.Serialize( summary );
		if ( ModeId == ZGameModeId.Coop ) SaveCoopSession();

		// Authentic round-end audio across ALL modes (#104): warningbell1.wav (except CrisisResponse SWAT loss)
		if ( ModeId == ZGameModeId.CrisisResponse && winnerTeam == ZTeam.Terrorist )
			PlayGlobalMountedSoundRpc( "mount://gmod/sound/zbattle/criresp/failedSWAT.mp3.vsnd", 0.6f );
		else
			PlayWarningBellRpc( 0.55f );

		ZBotController.OnRoundEnded( this, winnerTeam );
	}

	private void CleanupRoundEntities()
	{
		foreach ( var p in Scene.GetAllComponents<ZPlayer>().ToArray() ) { p.GameObject.Enabled = false; p.GameObject.Destroy(); }
		foreach ( var s in Scene.GetAllComponents<ZSpectator>().ToArray() ) { s.GameObject.Enabled = false; s.GameObject.Destroy(); }
		foreach ( var g in Scene.GetAllComponents<ZThrownGrenade>().ToArray() ) g.GameObject.Destroy();
		foreach ( var pe in Scene.GetAllComponents<ZPlacedExplosive>().ToArray() ) pe.GameObject.Destroy();
		foreach ( var f in Scene.GetAllComponents<ZFireZone>().ToArray() ) f.GameObject.Destroy();
		foreach ( var sm in Scene.GetAllComponents<ZSmokeCloud>().ToArray() ) sm.GameObject.Destroy();
		foreach ( var cy in Scene.GetAllComponents<ZCyanideCloud>().ToArray() ) cy.GameObject.Destroy();
		foreach ( var b in Scene.GetAllComponents<ZBombEntity>().ToArray() ) b.GameObject.Destroy();
		DestroyAllFearStalkers( forceScan: true );
		foreach ( var ur in Scene.GetAllComponents<ZUnexplodedRocket>().ToArray() ) ur.GameObject.Destroy();
		foreach ( var m in Scene.GetAllComponents<ZMatchEntity>().ToArray() ) m.GameObject.Destroy();
		foreach ( var dw in Scene.GetAllComponents<ZDoorWedge>().ToArray() ) dw.GameObject.Destroy();
		foreach ( var md in Scene.GetAllComponents<ZMotionDetector>().ToArray() ) md.GameObject.Destroy();
		foreach ( var bb in Scene.GetAllComponents<ZBugbaitEntity>().ToArray() ) bb.GameObject.Destroy();
		foreach ( var tw in Scene.GetAllComponents<ZThrowableWeapon>().ToArray() ) tw.GameObject.Destroy();
		foreach ( var ts in Scene.GetAllComponents<ZThrownSpoon>().ToArray() ) ts.GameObject.Destroy();
		_coopPossessions.Clear();
		foreach ( var pd in ZPlayerData.All() )
		{
			pd.IsAlive = false;
			pd.IsIncapacitated = false;
			pd.ActivePlayer = null;
		}
		ZCorpse.ClearAll();
		Scene.GetSystem<ZBloodSystem>()?.ClearAll();
		ZDoor.ResetAll( Scene );
		ZExplosiveProp.ResetAll( Scene );
		ZLootSpawner.ClearAllLootProps( Scene );
	}

	private void Server_RequestRespawnLootProps()
	{
		if ( !IsAdminCaller() || !Scene.IsValid() ) return;
		ZLootSpawner.SpawnInitialLootProps( Scene, ModeId, HomicideSubMode );
		_nextLootPropTick = Time.Now + ZLootSpawner.PeriodicLootPropInterval;
		var callerPd = Rpc.Caller is not null ? ZPlayerData.For( Rpc.Caller ) : ZPlayerData.For( Connection.Host );
		callerPd?.ActivePlayer?.ChatNotice( "Respawned loot props.", ZNotifyTone.Good );
	}

	public ZPlayer SpawnPlayerForData( ZPlayerData pd, ZSpawnKind kind, bool freeze = false, ZSpawnKind? fallbackKind = null )
	{
		if ( !Networking.IsHost || !pd.IsValid() ) return null;
		if ( pd.ActivePlayer.IsValid() ) pd.ActivePlayer.GameObject.Destroy();

		// Hold spawning while server is finishing map boot or changing scenes
		if ( !pd.IsBot && pd.Network.Owner is not null && (_initialMapBootInFlight || ZMapLoader.IsLoadingMap) )
		{
			pd.IsAlive = false;
			pd.ActivePlayer = null;
			if ( !Scene.GetAllComponents<ZSpectator>().Any( x => x.IsValid() && x.Network.Owner == pd.Network.Owner ) )
				SpawnSpectator( pd.Network.Owner );
			return null;
		}

		if ( !pd.IsBot && pd.Network.Owner is not null )
		{
			foreach ( var s in Scene.GetAllComponents<ZSpectator>().Where( x => x.IsValid() && x.Network.Owner == pd.Network.Owner ).ToArray() )
				s.GameObject.Destroy();
		}

		var tf = PickSpawnTransform( kind, fallbackKind );
		pd.RpName = !string.IsNullOrWhiteSpace( pd.PreferredRpName ) ? pd.PreferredRpName : (pd.IsBot ? pd.RpName : ZAppearanceDatabase.RandomRpName());
		pd.OutfitId = string.IsNullOrWhiteSpace( pd.PreferredOutfit ) ? ZAppearanceDatabase.RandomCivilian().Id : pd.PreferredOutfit;
		pd.LastDeathCause = "";
		pd.IsIncapacitated = false;

		var p = ZPlayer.Spawn( Scene, pd, tf, pd.IsBot ? Connection.Host : pd.Network.Owner );
		if ( p.IsValid() ) p.IsFrozen = freeze;
		return p;
	}

	private Transform PickSpawnTransform( ZSpawnKind kind, ZSpawnKind? fallbackKind = null )
	{
		var activeSpawns = GetCachedActiveSpawns();
		if ( activeSpawns.Count == 0 )
			return new Transform( new Vector3( Game.Random.Float( -200, 200 ), Game.Random.Float( -200, 200 ), 16 ), Rotation.Identity );

		_spawnCandidates.Clear();
		for ( int i = 0; i < activeSpawns.Count; i++ )
		{
			if ( activeSpawns[i].Kind == kind ) _spawnCandidates.Add( activeSpawns[i] );
		}
		if ( _spawnCandidates.Count == 0 && fallbackKind.HasValue )
		{
			for ( int i = 0; i < activeSpawns.Count; i++ )
			{
				if ( activeSpawns[i].Kind == fallbackKind.Value ) _spawnCandidates.Add( activeSpawns[i] );
			}
		}
		if ( _spawnCandidates.Count == 0 )
		{
			var simpleKind = ZCustomSpawnStore.NormalizeToSimpleKind( kind );
			if ( simpleKind != kind )
			{
				for ( int i = 0; i < activeSpawns.Count; i++ )
				{
					if ( activeSpawns[i].Kind == simpleKind ) _spawnCandidates.Add( activeSpawns[i] );
				}
			}
		}
		if ( _spawnCandidates.Count == 0 && fallbackKind.HasValue )
		{
			var simpleFallback = ZCustomSpawnStore.NormalizeToSimpleKind( fallbackKind.Value );
			if ( simpleFallback != fallbackKind.Value )
			{
				for ( int i = 0; i < activeSpawns.Count; i++ )
				{
					if ( activeSpawns[i].Kind == simpleFallback ) _spawnCandidates.Add( activeSpawns[i] );
				}
			}
		}
		if ( _spawnCandidates.Count == 0 )
		{
			for ( int i = 0; i < activeSpawns.Count; i++ )
			{
				var k = activeSpawns[i].Kind;
				if ( k is ZSpawnKind.Player or ZSpawnKind.TeamA or ZSpawnKind.TeamB )
					_spawnCandidates.Add( activeSpawns[i] );
			}
		}
		var pts = _spawnCandidates.Count > 0 ? _spawnCandidates : activeSpawns;

		_spawnExistingPos.Clear();
		SyncManagedPlayersIfEmpty();
		for ( int i = 0; i < _managedPlayers.Count; i++ )
		{
			var mp = _managedPlayers[i];
			if ( mp.IsValid() && mp.ActivePlayer.IsValid() )
				_spawnExistingPos.Add( mp.ActivePlayer.WorldPosition );
		}

		ZSpawnPoint best = pts[Game.Random.Int( 0, pts.Count - 1 )];
		if ( _spawnExistingPos.Count > 0 )
		{
			float bestMinSq = -1f;
			int samples = Math.Min( 12, pts.Count );
			for ( int s = 0; s < samples; s++ )
			{
				var cand = pts[Game.Random.Int( 0, pts.Count - 1 )];
				var cpos = cand.WorldPosition;
				float minSq = float.MaxValue;
				for ( int e = 0; e < _spawnExistingPos.Count; e++ )
				{
					float dSq = (_spawnExistingPos[e] - cpos).LengthSquared;
					if ( dSq < minSq ) minSq = dSq;
				}
				if ( minSq > bestMinSq ) { bestMinSq = minSq; best = cand; }
			}
		}
		var basePos = best.WorldPosition + Vector3.Up * 4f;
		var jitter = new Vector3( Game.Random.Float( -16f, 16f ), Game.Random.Float( -16f, 16f ), 0f );
		var checkStart = basePos + Vector3.Up * 36f;
		var tr = Scene.Trace.Ray( checkStart, checkStart + jitter ).Radius( 10f ).WithoutTags( "player", "trigger", "effect", "pickup" ).Run();
		var spawnPos = tr.Hit ? basePos : basePos + jitter;
		return new Transform( spawnPos, best.WorldRotation );
	}

	private static bool IsPlayerArmedHostile( ZPlayer ply )
	{
		if ( !ply.IsValid() || !ply.Inventory.IsValid() ) return false;
		var def = ply.Inventory.ActiveDef;
		if ( def is null ) return false;
		return def.IsFirearm || def.Category is ZWeaponCategory.Melee or ZWeaponCategory.Grenade or ZWeaponCategory.Explosive or ZWeaponCategory.Traitor;
	}

	private static bool IsPlayerAimingAt( ZPlayer shooter, ZPlayer target )
	{
		if ( !shooter.IsValid() || !target.IsValid() || !IsPlayerArmedHostile( shooter ) ) return false;
		var eye = shooter.GetEyeTransform();
		var toTarget = (target.GetEyeTransform().Position - eye.Position);
		if ( toTarget.LengthSquared < 1f ) return true;
		float dot = Vector3.Dot( eye.Forward.Normal, toTarget.Normal );
		return dot > (shooter.IsAiming ? 0.80f : 0.90f);
	}

	public void OnPlayerHarmed( ZPlayer victim, GameObject attackerGo, float harm, string weaponId )
	{
		if ( !Networking.IsHost || State != ZRoundState.Active || harm <= 0f ) return;
		var attacker = attackerGo?.GetComponentInParent<ZPlayer>();
		if ( !victim.IsValid() || !attacker.IsValid() || victim == attacker ) return;
		if ( !victim.PlayerData.IsValid() || !attacker.PlayerData.IsValid() ) return;

		var victimId = victim.PlayerData.GameObject.Id;
		var attackerId = attacker.PlayerData.GameObject.Id;
		attacker.PlayerData.LastAttackedAt = Time.Now;

		// Track total harm in DM for Most Violent Player award (sv_dm.lua:267-305)
		if ( ModeId == ZGameModeId.DM )
			_dmTotalHarm[attackerId] = _dmTotalHarm.GetValueOrDefault( attackerId ) + harm;

		if ( !ZConVars.GuiltEnabled ) return;
		if ( ModeId is ZGameModeId.DM or ZGameModeId.Superfighters or ZGameModeId.ScugArena or ZGameModeId.Sandbox or ZGameModeId.HomicideFear ) return;
		if ( ZMath.AreEnemies( attacker.Team, victim.Team, attacker.Role, victim.Role, ModeId ) ) return;

		// Missing Lua exemptions (sv_guilt.lua:197-198, 280-284)
		if ( attacker.Organism?.BerserkActive == true ) return;
		bool attackerIsLaw = attacker.Role is ZRole.Police or ZRole.SWAT or ZRole.NationalGuard;
		if ( !attackerIsLaw && victim.PlayerData.Guilt > 1f ) return;
		if ( attackerIsLaw && (IsPlayerArmedHostile( victim ) || Time.Now - victim.PlayerData.LastAttackedAt < 15f) ) return;

		// Cap cumulative harm per (victim, attacker) at MaximumHarm = 10f
		if ( !_harmDone.TryGetValue( victimId, out var harmDict ) )
			_harmDone[victimId] = harmDict = new();
		float prevHarm = harmDict.GetValueOrDefault( attackerId );
		float cappedHarm = MathF.Min( 10f, prevHarm + harm );
		float deltaHarm = cappedHarm - prevHarm;
		if ( deltaHarm <= 0.001f ) return;
		harmDict[attackerId] = cappedHarm;

		float amt = deltaHarm / 10f;
		float modeMul = ModeId is ZGameModeId.Coop or ZGameModeId.Defense ? 1.5f : 1f;
		float victimKarmaMul = Math.Clamp( victim.PlayerData.Karma / 100f, 1f, 1.2f );
		float selfDefMul = IsPlayerAimingAt( victim, attacker ) ? 0.5f : 1f;
		float retaliationHarm = _harmDone.TryGetValue( attackerId, out var retDict ) ? retDict.GetValueOrDefault( victimId ) : 0f;
		float retMul = 1f - Math.Clamp( retaliationHarm / 10f, 0f, 1f );

		attacker.PlayerData.Guilt += amt * 60f;
		float karmaLoss = amt * 20f * modeMul * victimKarmaMul * selfDefMul * retMul;
		attacker.PlayerData.Karma = Math.Clamp( attacker.PlayerData.Karma - karmaLoss, 0f, 120f );

		if ( !_karmaLost.TryGetValue( victimId, out var lostDict ) )
			_karmaLost[victimId] = lostDict = new();
		lostDict[attackerId] = lostDict.GetValueOrDefault( attackerId ) + karmaLoss;
	}

	public void OnPlayerDied( ZPlayer victim, GameObject attackerGo, string weaponId, string cause )
	{
		if ( !Networking.IsHost || !victim.IsValid() ) return;
		ZBombEntity.ReleaseBotCarrier( victim );
		var attacker = attackerGo?.GetComponentInParent<ZPlayer>();
		ZBotController.NotifyPlayerDied( this, victim, attacker, cause );
		if ( victim.PlayerData.IsValid() && (attacker == victim || (attacker is null && (cause?.Contains( "suicide", StringComparison.OrdinalIgnoreCase ) ?? false))) )
		{
			victim.PlayerData.Suicides++;
		}
		if ( ModeId == ZGameModeId.DM && victim.PlayerData.IsValid() )
		{
			victim.PlayerData.Skill = MathF.Max( 0f, victim.PlayerData.Skill - 0.1f );
		}
		if ( attacker.IsValid() && attacker != victim && attacker.PlayerData.IsValid() )
		{
			bool enemy = ZMath.AreEnemies( attacker.Team, victim.Team, attacker.Role, victim.Role, ModeId );
			if ( enemy )
			{
				attacker.PlayerData.Kills++;
				// Only Homicide traitor kills award per-kill XP & skill (sv_homicide.lua:1460)
				if ( ModeId == ZGameModeId.Homicide && attacker.Role == ZRole.Traitor )
				{
					attacker.PlayerData.Experience += Game.Random.Int( 10, 15 );
					attacker.PlayerData.Skill += Game.Random.Float( 0.025f, 0.075f );
					attacker.PlayerData.Money += 1;
				}
				// CStrike kill money ($1000, scaled if harm tracked; TDM has no kill money)
				if ( ModeId == ZGameModeId.CStrike )
					attacker.PlayerData.Money = Math.Min( 16000, attacker.PlayerData.Money + 1000 );
				if ( attacker.Organism?.BerserkActive == true ) attacker.Organism.Berserk += 0.5f;
			}
			else if ( victim.PlayerData.IsValid() )
			{
				var victimId = victim.PlayerData.GameObject.Id;
				var attackerId = attacker.PlayerData.GameObject.Id;
				if ( ModeId == ZGameModeId.CStrike )
				{
					attacker.PlayerData.Money = Math.Max( 0, attacker.PlayerData.Money - 1000 );
					victim.PlayerData.Money = Math.Min( 16000, victim.PlayerData.Money + 1000 );
				}
				float lostKarma = _karmaLost.TryGetValue( victimId, out var lostDict ) ? lostDict.GetValueOrDefault( attackerId ) : 0f;
				if ( lostKarma > 0.01f )
				{
					victim.PlayerData.LastTkAttackerId = attackerId;
					victim.PlayerData.ForgivePromptUntil = Time.Now + 6f;
					victim.PlayerData.ForgiveKarmaAmount = lostKarma;
				}
			}
		}

		// Automatic fast respawn in Waiting (unarmed) or admin Sandbox (never force-respawn spectators)
		if ( State == ZRoundState.Waiting && victim.PlayerData.IsValid() && !victim.PlayerData.IsSpectator )
		{
			_ = RespawnWaitingDelayed( victim.PlayerData, 2f, RoundCount );
		}
		else if ( ModeId == ZGameModeId.Sandbox && victim.PlayerData.IsValid() && !victim.PlayerData.IsSpectator )
		{
			var pd = victim.PlayerData;
			_ = RespawnDelayed( pd, 2f, RoundCount );
		}
	}

	private async Task RespawnWaitingDelayed( ZPlayerData pd, float delay, int roundId )
	{
		await Task.DelaySeconds( delay );
		if ( !Networking.IsHost || !pd.IsValid() || !IsValid || State != ZRoundState.Waiting || RoundCount != roundId || pd.IsSpectator || pd.IsAlive ) return;
		SpawnWaitingPlayer( pd );
	}

	private async Task RespawnDelayed( ZPlayerData pd, float delay, int roundId )
	{
		await Task.DelaySeconds( delay );
		if ( !Networking.IsHost || !pd.IsValid() || !IsValid || ModeId != ZGameModeId.Sandbox || RoundCount != roundId || pd.IsSpectator || pd.IsAlive ) return;
		if ( !ZConVars.AdminToolsEnabled )
		{
			SpawnWaitingPlayer( pd );
			return;
		}
		pd.Role = ZRole.Sandbox;
		pd.Team = ZTeam.Neutral;
		pd.PlayerClass = ZPlayerClassId.Default;
		pd.Money = 99999;
		var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
		GiveSandboxLoadout( p, pd.IsBot );
	}

	private static void GiveSandboxLoadout( ZPlayer p, bool isBot )
	{
		if ( !p.IsValid() || !p.Inventory.IsValid() ) return;
		p.Inventory.Give( "weapon_m4a1", 5 );
		p.Inventory.Give( "weapon_glock17", 4 );
		p.Inventory.Give( "weapon_buck200knife", 0 );
		p.Inventory.Give( "weapon_medkit_sh", 0 );
		if ( !isBot )
		{
			p.Inventory.Give( "weapon_tourniquet", 0 );
			p.Inventory.Give( "weapon_bandage_sh", 0 );
		}
		p.Inventory.Give( "weapon_hg_grenade_tpik", 0 );
		p.Inventory.SelectSlot( 1 );
	}

	private void Server_RequestForgiveTeamkill()
	{
		ForgiveTeamkill( ZPlayerData.For( Rpc.Caller ) );
	}

	public void ForgiveTeamkill( ZPlayerData victim )
	{
		if ( !Networking.IsHost || !victim.IsValid() || victim.ForgivePromptUntil < Time.Now ) return;
		var victimId = victim.GameObject.Id;
		var attackerId = victim.LastTkAttackerId;
		var attacker = Scene.Directory.FindByGuid( attackerId )?.GetComponent<ZPlayerData>();
		float restore = victim.ForgiveKarmaAmount;
		if ( _karmaLost.TryGetValue( victimId, out var lostDict ) && lostDict.TryGetValue( attackerId, out var tracked ) )
		{
			if ( tracked > 0f ) restore = tracked;
			lostDict.Remove( attackerId );
		}
		if ( _harmDone.TryGetValue( victimId, out var harmDict ) )
			harmDict.Remove( attackerId );
		if ( attacker.IsValid() && restore > 0f )
		{
			attacker.Karma = Math.Min( 120f, attacker.Karma + restore );
			attacker.Guilt = Math.Max( 0f, attacker.Guilt - 35f );
		}
		victim.ForgiveKarmaAmount = 0f;
		victim.ForgivePromptUntil = 0f;
	}
	private static string ApplyMedicalSpeech( ZPlayer ply, string text )
	{
		var o = ply.Organism;
		if ( o.O2 < 15f ) return "...";
		if ( o.Pain > 80f ) return Game.Random.FromArray( SharpPainScreams );

		if ( o.Jaw >= 0.8f || o.JawDislocation )
		{
			o.PainAdd += 10f;
			ply.Notify( "My jaw is really hurting when I speak.", ZNotifyTone.Warn, 4f, "painfromjawspeak", 60f );
			var arr = text.ToCharArray();
			for ( int i = 0; i < arr.Length; i++ )
				if ( arr[i] != ' ' && Game.Random.Int( 1, 3 ) == 1 ) arr[i] = '-';
			text = new string( arr );
		}

		float bn = o.BrainNorm;
		if ( bn > 0.05f )
		{
			if ( bn > 0.15f && Game.Random.Int( 1, 4 ) == 1 )
				return "...";

			var arr = text.ToCharArray();
			int swapDenom = bn > 0.14f ? 2 : 3;
			for ( int i = 0; i < arr.Length - 1; i += 2 )
			{
				if ( Game.Random.Int( 1, swapDenom ) == 1 )
					(arr[i], arr[i + 1]) = (arr[i + 1], arr[i]);
			}
			if ( bn > 0.14f )
			{
				for ( int i = 0; i < arr.Length; i++ )
				{
					if ( arr[i] != ' ' && Game.Random.Int( 1, 3 ) == 1 )
						arr[i] = Game.Random.Int( 0, 1 ) == 0 ? 'm' : 'b';
				}
				if ( Game.Random.Int( 0, 1 ) == 0 )
					Array.Reverse( arr );
			}
			text = new string( arr );
		}

		return text;
	}

	private void Server_SendChatMessage( string rawText, bool whisper )
	{
		if ( string.IsNullOrWhiteSpace( rawText ) ) return;
		var text = rawText.Trim();
		if ( text.Length > 256 ) text = text.Substring( 0, 256 );
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() ) return;

		// RTV chat commands (work alive or dead; accept bare "rtv"/"кем" per sv_rtv.lua)
		var lower = text.ToLowerInvariant();
		if ( lower is "rtv" or "!rtv" or "/rtv" or "кем" or "!кем" )
		{
			HandleRtvRequest( Rpc.Caller, pd );
			return;
		}
		if ( lower is "!forcertv" or "!ащксукем" or "/forcertv" )
		{
			if ( IsAdminCaller() ) StartRtv( 20f );
			return;
		}
		if ( lower.StartsWith( "!map ", StringComparison.Ordinal ) || lower.StartsWith( "/map ", StringComparison.Ordinal )
			|| lower is "!map" or "/map" )
		{
			if ( !IsAdminCaller() )
			{
				pd.ActivePlayer?.ChatNotice( "Смена карты доступна только администраторам.", ZNotifyTone.Warn );
				return;
			}
			string arg = text.Length > 4 ? text[4..].Trim() : "";
			if ( string.IsNullOrWhiteSpace( arg ) )
			{
				DeliverChatRpc( "System", "Использование: !map <Workshop ID | org.mapname | URL> (например: !map facepunch.construct или !map 3819060209)", (int)ZChatChannel.System, new Color( 0.85f, 0.85f, 0.9f ), Vector3.Zero, 0f, 0f, 0, 0, false, false, false );
				return;
			}
			Server_RequestLoadMap( arg );
			return;
		}

		var ply = pd.ActivePlayer;
		bool alive = ply.IsValid() && ply.Organism.IsValid() && ply.Organism.Alive;

		// /kill / !kill / /suicide / !suicide — ALWAYS work when alive, INCLUDING while unconscious (Otrub) or handcuffed!
		if ( lower is "/kill" or "!kill" )
		{
			if ( alive )
			{
				ply.Organism.LastDeathCause = ply.Organism.Otrub ? "Succumbed while unconscious (/kill)" : "Self-inflicted (/kill)";
				ply.Organism.KillOrganism( explodeHead: false );
			}
			return;
		}
		if ( lower is "/suicide" or "!suicide" )
		{
			if ( alive )
			{
				if ( ply.Organism.Otrub )
				{
					ply.Organism.LastDeathCause = "Succumbed while unconscious (/suicide)";
					ply.Organism.KillOrganism( explodeHead: false );
				}
				else if ( !ply.Organism.Handcuffed )
				{
					ply.Weapons?.HostToggleSuicide();
				}
			}
			return;
		}

		// /admin <name|steamid> & /unadmin <name|steamid> (SuperAdmin only: Host or Owner)
		if ( lower.StartsWith( "/admin " ) || lower.StartsWith( "!admin " ) || lower.StartsWith( "/unadmin " ) || lower.StartsWith( "!unadmin " ) )
		{
			if ( !IsSuperAdminCaller() ) return;
			bool grant = lower.StartsWith( "/admin " ) || lower.StartsWith( "!admin " );
			string q = text.Substring( grant ? 7 : 9 ).Trim();
			ulong targetSid = 0;
			if ( ulong.TryParse( q, out ulong parsedSid ) && parsedSid > 100000UL )
			{
				targetSid = parsedSid;
			}
			else if ( !string.IsNullOrEmpty( q ) )
			{
				var match = ZPlayerData.All().FirstOrDefault( p => !p.IsBot && p.SteamId > 0
					&& ((p.DisplayName?.Contains( q, StringComparison.OrdinalIgnoreCase ) ?? false)
						|| (p.RpName?.Contains( q, StringComparison.OrdinalIgnoreCase ) ?? false)) );
				if ( match.IsValid() ) targetSid = match.SteamId;
			}
			if ( targetSid > 0 ) RequestSetAdminRpc( targetSid, grant );
			return;
		}

		// /noclip & spawn editor admin chat commands
		if ( lower is "/noclip" or "!noclip" )
		{
			if ( IsAdminCaller() && alive )
				ply.HostToggleNoclip();
			return;
		}
		if ( lower is "/delspawn" or "!delspawn" )
		{
			if ( IsAdminCaller() && alive )
				RequestRemoveNearestCustomSpawnRpc( ply.WorldPosition, -1 );
			return;
		}
		if ( lower is "/undospawn" or "!undospawn" )
		{
			if ( IsAdminCaller() )
				RequestUndoLastCustomSpawnRpc();
			return;
		}
		if ( lower is "/addspawn" or "!addspawn" || lower.StartsWith( "/addspawn " ) || lower.StartsWith( "!addspawn " ) )
		{
			if ( IsAdminCaller() && alive )
			{
				var arg = text.Length > 10 ? text.Substring( 10 ).Trim() : "";
				ZSpawnKind kind = ZSpawnKind.Player;
				if ( !string.IsNullOrEmpty( arg ) && ZCustomSpawnStore.TryParseSimpleKind( arg, out var parsed ) )
					kind = parsed;
				RequestAddCustomSpawnRpc( (int)kind, ply.WorldPosition, ply.SyncedEyeAngles.yaw );
			}
			return;
		}
		if ( lower is "/clearspawns" or "!clearspawns" || lower.StartsWith( "/clearspawns " ) || lower.StartsWith( "!clearspawns " ) )
		{
			if ( IsAdminCaller() )
			{
				var arg = text.Length > 13 ? text.Substring( 13 ).Trim() : "";
				int filter = -1;
				if ( !string.IsNullOrEmpty( arg ) && ZCustomSpawnStore.TryParseSimpleKind( arg, out var parsedKind ) )
					filter = (int)parsedKind;
				RequestClearCustomSpawnsRpc( filter );
			}
			return;
		}

		// /drop / !drop / *drop active weapon (sv_drop.lua:60-71)
		if ( lower is "/drop" or "!drop" or "*drop" )
		{
			if ( alive && !ply.Organism.Otrub && !ply.Organism.Handcuffed && ply.Inventory.IsValid() )
				ply.Inventory.DropActive( gentle: false );
			return;
		}

		bool openComms = State is ZRoundState.Waiting or ZRoundState.Preparing or ZRoundState.RoundEnd or ZRoundState.MapVote || RtvActive;

		// Living player speech gates (Gordon Freeman mute, Otrub, HoldingBreath)
		if ( alive && !openComms )
		{
			if ( ply.Organism.Otrub ) return;
			if ( ply.Organism.HoldingBreath ) return;
			if ( ply.PlayerClass == ZPlayerClassId.Gordon ) return;
		}

		// Parse whisper & radio prefixes
		bool forceRadio = false;
		if ( lower.StartsWith( "/w " ) ) { text = text.Substring( 3 ).Trim(); whisper = true; lower = text.ToLowerInvariant(); }
		else if ( lower.StartsWith( "/whisper " ) ) { text = text.Substring( 9 ).Trim(); whisper = true; lower = text.ToLowerInvariant(); }
		else if ( lower.StartsWith( "/r " ) || lower.StartsWith( "/radio " ) )
		{
			text = text.Substring( lower.StartsWith( "/r " ) ? 3 : 7 ).Trim();
			forceRadio = true;
			lower = text.ToLowerInvariant();
		}
		if ( string.IsNullOrWhiteSpace( text ) ) return;

		// RP proximity commands (/me, /it, /try, /qa, /roll) per sh_rpchatcommands.lua:3-29
		if ( alive && !openComms && !forceRadio )
		{
			var originRp = ply.GetEyeTransform().Position;
			bool isBerserkRp = ply.Organism.BerserkActive;
			bool isFurryRp = ply.PlayerClass == ZPlayerClassId.Furry;
			if ( lower.StartsWith( "/me " ) )
			{
				var arg = text.Substring( 4 ).Trim();
				if ( !string.IsNullOrEmpty( arg ) )
					DeliverChatRpc( "*", $"{pd.RpName} {arg}", (int)ZChatChannel.Local, Color.Parse( "#ffffaf" ) ?? Color.Yellow, originRp, 512f, 3000f, 0, (int)pd.Team, false, isBerserkRp, isFurryRp );
				return;
			}
			if ( lower.StartsWith( "/it " ) )
			{
				var arg = text.Substring( 4 ).Trim();
				if ( !string.IsNullOrEmpty( arg ) )
					DeliverChatRpc( "*", $"{arg} - {pd.RpName}", (int)ZChatChannel.Local, Color.Parse( "#8c8cc8" ) ?? Color.Cyan, originRp, 512f, 3000f, 0, (int)pd.Team, false, isBerserkRp, isFurryRp );
				return;
			}
			if ( lower.StartsWith( "/try " ) )
			{
				var arg = text.Substring( 5 ).Trim();
				if ( !string.IsNullOrEmpty( arg ) )
				{
					string res = Game.Random.Int( 0, 1 ) == 0 ? "SUCCESS" : "FAIL";
					DeliverChatRpc( "*", $"{pd.RpName} tries to {arg} — [{res}]", (int)ZChatChannel.Local, Color.Parse( "#78c8ff" ) ?? Color.Cyan, originRp, 512f, 3000f, 0, (int)pd.Team, false, isBerserkRp, isFurryRp );
				}
				return;
			}
			if ( lower.StartsWith( "/qa " ) )
			{
				var arg = text.Substring( 4 ).Trim();
				if ( !string.IsNullOrEmpty( arg ) )
					DeliverChatRpc( "*", $"¿ {arg} ? - {pd.RpName}", (int)ZChatChannel.Local, Color.Parse( "#ffa0ff" ) ?? Color.Magenta, originRp, 512f, 3000f, 0, (int)pd.Team, false, isBerserkRp, isFurryRp );
				return;
			}
			if ( lower == "/roll" || lower.StartsWith( "/roll " ) )
			{
				int maxRoll = 100;
				if ( text.Length > 6 && int.TryParse( text.Substring( 6 ).Trim(), out var parsed ) )
					maxRoll = Math.Clamp( parsed, 2, 1000 );
				int rolled = Game.Random.Int( 1, maxRoll );
				DeliverChatRpc( "[ROLL]", $"{pd.RpName} rolled {rolled} (1-{maxRoll})", (int)ZChatChannel.Local, Color.Parse( "#ffd27d" ) ?? Color.Yellow, originRp, 512f, 3000f, 0, (int)pd.Team, false, isBerserkRp, isFurryRp );
				return;
			}
		}

		// Traitor secret chat (/t ...)
		if ( lower.StartsWith( "/t " ) && pd.Role == ZRole.Traitor )
		{
			var secret = text.Substring( 3 ).Trim();
			if ( !string.IsNullOrEmpty( secret ) )
				DeliverChatRpc( $"[TRAITOR] {pd.RpName}", secret, (int)ZChatChannel.Traitor, Color.Red, Vector3.Zero, 0f, 0f, pd.RadioChannelTenths, (int)ZTeam.Traitor, false, false, false );
			return;
		}

		if ( !alive && !openComms )
		{
			DeliverChatRpc( $"*DEAD* {pd.DisplayName}", text, (int)ZChatChannel.Dead, new Color( 0.45f, 0.72f, 1f ), Vector3.Zero, 0f, 0f, 0, 0, false, false, false );
			return;
		}

		// Medical speech corruption for living players during active comms
		if ( alive && !openComms )
		{
			text = ApplyMedicalSpeech( ply, text );
			if ( ply.PlayerClass == ZPlayerClassId.Combine )
				BroadcastSound3D( "mount://gmod/sound/npc/metropolice/vo/on1.wav.vsnd", ply.GetEyeTransform().Position, 0.55f, Game.Random.Float( 0.95f, 1.05f ), 900f );
		}

		bool hasRadioEnabled = alive && pd.RadioEnabled && ply.Inventory?.HasWeapon( "weapon_walkie_talkie" ) == true;
		if ( forceRadio )
		{
			if ( !hasRadioEnabled )
			{
				if ( alive ) ply.ChatNotice( "You need an enabled walkie-talkie to use radio chat.", ZNotifyTone.Warn );
				return;
			}
		}
		bool radio = !openComms && (forceRadio || (hasRadioEnabled && ply.Inventory?.ActiveWeaponId == "weapon_walkie_talkie"));

		string sender = openComms ? pd.DisplayName : pd.RpName;
		var origin = alive ? ply.GetEyeTransform().Position : Vector3.Zero;
		float clearDist = whisper ? 64f : 512f;
		float maxDist = whisper ? 100f : 3000f;
		bool isBerserk = alive && ply.Organism.BerserkActive;
		bool isFurry = alive && ply.PlayerClass == ZPlayerClassId.Furry;
		ZChatChannel ch = openComms ? ZChatChannel.Global : radio ? ZChatChannel.Radio : ZChatChannel.Local;

		if ( radio && alive )
		{
			int beepIdx = Game.Random.Int( 1, 8 );
			BroadcastSound3D( $"mount://gmod/sound/radio/voip_end_transmit_beep_0{beepIdx}.wav.vsnd", origin, 0.45f, Game.Random.Float( 0.95f, 1.05f ), 700f );
		}

		DeliverChatRpc( sender, text, (int)ch, pd.NameColor, origin, clearDist, maxDist, pd.RadioChannelTenths, (int)pd.Team, whisper && !openComms, isBerserk, isFurry );
	}
	public bool EmitBotChat( ZPlayerData pd, string text, bool whisper = false, bool forceDead = false, bool preferRadio = false, bool isRoundEnd = false )
	{
		if ( !Networking.IsHost || !pd.IsValid() || !pd.IsBot || string.IsNullOrWhiteSpace( text ) ) return false;
		string mode = (ZConVars.BotChat ?? "ru").Trim().ToLowerInvariant();
		if ( mode == "off" ) return false;

		float now = Time.Now;
		var botGuid = pd.GameObject.Id;
		if ( _botChatCooldown.TryGetValue( botGuid, out float botReady ) && now < botReady ) return false;
		if ( isRoundEnd )
		{
			if ( now - _lastRoundEndChatAt < 1.1f ) return false;
			_lastRoundEndChatAt = now;
		}
		else if ( now < _nextGlobalBotChatAt )
		{
			return false;
		}

		string clean = text.Trim();
		if ( clean.Length > 120 ) clean = clean[..120];

		_botChatCooldown[botGuid] = now + (isRoundEnd ? 25f : Game.Random.Float( 45f, 110f ));
		if ( !isRoundEnd )
			_nextGlobalBotChatAt = now + Game.Random.Float( 14f, 28f );

		bool openComms = State is ZRoundState.Waiting or ZRoundState.RoundEnd || ModeId == ZGameModeId.Sandbox;
		var ply = pd.ActivePlayer;
		bool alive = !forceDead && ply.IsValid() && ply.Organism.IsValid() && ply.Organism.Alive;

		if ( !alive && !openComms )
		{
			DeliverChatRpc( $"*DEAD* {pd.DisplayName}", clean, (int)ZChatChannel.Dead, new Color( 0.45f, 0.72f, 1f ), Vector3.Zero, 0f, 0f, 0, 0, false, false, false );
			return true;
		}

		if ( alive && !openComms )
		{
			clean = ApplyMedicalSpeech( ply, clean );
			if ( string.IsNullOrWhiteSpace( clean ) ) return false;
			if ( ply.PlayerClass == ZPlayerClassId.Combine )
				BroadcastSound3D( "mount://gmod/sound/npc/metropolice/vo/on1.wav.vsnd", ply.GetEyeTransform().Position, 0.55f, Game.Random.Float( 0.95f, 1.05f ), 900f );
		}

		bool hasRadio = alive && pd.RadioEnabled && ply.Inventory?.HasWeapon( "weapon_walkie_talkie" ) == true;
		bool useRadio = !openComms && preferRadio && hasRadio;
		string sender = openComms ? pd.DisplayName : pd.RpName;
		var origin = alive ? ply.GetEyeTransform().Position : Vector3.Zero;
		float clearDist = whisper ? 64f : 512f;
		float maxDist = whisper ? 100f : 3000f;
		bool isBerserk = alive && ply.Organism.BerserkActive;
		bool isFurry = alive && ply.PlayerClass == ZPlayerClassId.Furry;
		ZChatChannel ch = openComms ? ZChatChannel.Global : useRadio ? ZChatChannel.Radio : ZChatChannel.Local;

		if ( useRadio && alive )
		{
			int beepIdx = Game.Random.Int( 1, 8 );
			BroadcastSound3D( $"mount://gmod/sound/radio/voip_end_transmit_beep_0{beepIdx}.wav.vsnd", origin, 0.45f, Game.Random.Float( 0.95f, 1.05f ), 700f );
		}

		DeliverChatRpc( sender, clean, (int)ch, pd.NameColor, origin, clearDist, maxDist, pd.RadioChannelTenths, (int)pd.Team, whisper && !openComms, isBerserk, isFurry );
		return true;
	}

	private void Server_RequestSetMode( int modeInt, int subInt, bool immediate )
	{
		if ( !IsAdminCaller() ) return;
		if ( !Enum.IsDefined( typeof( ZGameModeId ), modeInt ) ) return;
		if ( !Enum.IsDefined( typeof( ZHomicideSubMode ), subInt ) ) subInt = (int)ZHomicideSubMode.Standard;

		NextModeId = (ZGameModeId)modeInt;
		_nextHomicideSubMode = (ZHomicideSubMode)subInt;
		_manualNextModeOverride = !immediate;
		if ( immediate )
		{
			ModeId = NextModeId;
			HomicideSubMode = _nextHomicideSubMode;
			DefenseSubMode = _nextDefenseSubMode;
			BeginPreparing( forceFreshMatch: true );
		}
		else
		{
			BroadcastAnnouncement( $"Next mode: {ZMath.GameModeFullTitle( NextModeId, _nextHomicideSubMode, _nextDefenseSubMode )}", ZNotifyTone.Info );
		}
	}

	private void Server_RequestSetDefenseSubMode( int subInt )
	{
		if ( !IsAdminCaller() || !Enum.IsDefined( typeof( ZDefenseSubMode ), subInt ) ) return;
		_nextDefenseSubMode = (ZDefenseSubMode)subInt;
		DefenseSubMode = _nextDefenseSubMode;
		BroadcastAnnouncement( $"Defense submode: {DefenseSubMode}", ZNotifyTone.Info );
	}

	private void Server_RequestRestartRound() { if ( IsAdminCaller() ) BeginPreparing( forceFreshMatch: true ); }
	private void Server_RequestAddBots( int count ) { if ( IsAdminCaller() ) SpawnBots( Math.Clamp( count, 1, 12 ) ); }
	private void Server_RequestKickBots()
	{
		if ( !IsAdminCaller() ) return;
		ZConVars.AutoBots = 0;
		KickAllBots();
	}
	private void Server_RequestSetTimeOfDay( int tod ) { if ( IsAdminCaller() && Enum.IsDefined( typeof( ZTimeOfDay ), tod ) ) TimeOfDay = (ZTimeOfDay)tod; }
	private void Server_RequestSetAmbientTemp( float temp ) { if ( IsAdminCaller() ) AmbientTemperature = Math.Clamp( temp, -40f, 65f ); }
	private void Server_RequestToggleConVar( string key )
	{
		if ( !IsAdminCaller() ) return;
		switch ( key )
		{
			case "infstamina": ZConVars.InfStamina = !ZConVars.InfStamina; break;
			case "hunger": ZConVars.HungerSystem = !ZConVars.HungerSystem; break;
			case "temp": ZConVars.TemperatureSystem = !ZConVars.TemperatureSystem; break;
			case "slings": ZConVars.EnforceSlings = !ZConVars.EnforceSlings; break;
			case "tinnitus": ZConVars.ShootTinnitus = !ZConVars.ShootTinnitus; break;
			case "physbullets": ZConVars.PhysBullets = !ZConVars.PhysBullets; break;
			case "ragdollcombat": ZConVars.RagdollCombat = !ZConVars.RagdollCombat; break;
			case "inertia": ZConVars.InertiaEnabled = !ZConVars.InertiaEnabled; break;
			case "divejump": ZConVars.DiveJump = !ZConVars.DiveJump; break;
			case "fallonsideland": ZConVars.FallOnSideLand = !ZConVars.FallOnSideLand; break;
			case "shittyfake": ZConVars.ShittyFake = !ZConVars.ShittyFake; break;
			case "guilt": ZConVars.GuiltEnabled = !ZConVars.GuiltEnabled; break;
			case "sandboxmusic": ZConVars.SandboxMusic = !ZConVars.SandboxMusic; break;
			case "fullrealism": ZConVars.FullRealismMode = !ZConVars.FullRealismMode; break;
			case "jumpshoot": ZConVars.AllowJumpShoot = !ZConVars.AllowJumpShoot; break;
			case "fakestamina": ZConVars.FakeStamina = !ZConVars.FakeStamina; break;
			case "sandboxcombat": ZBotController.SandboxCombat = !ZBotController.SandboxCombat; break;
			case "botspacify": ZBotController.BotsPacified = !ZBotController.BotsPacified; break;
			case "autobots":
				ZConVars.AutoBots = ZConVars.AutoBots switch { 0 => 4, 4 => 6, 6 => 8, 8 => 12, _ => 0 };
				TickBotBackfill( immediate: true );
				break;
			case "botskill":
				ZConVars.BotSkill = ZConVars.BotSkill < 0.8f ? 1.0f : ZConVars.BotSkill < 1.2f ? 1.35f : 0.6f;
				break;
			case "botchat":
				ZConVars.BotChat = (ZConVars.BotChat ?? "ru").Trim().ToLowerInvariant() switch
				{
					"ru" => "en",
					"en" => "off",
					_ => "ru"
				};
				break;
			case "botsleepempty":
				ZConVars.BotSleepEmpty = !ZConVars.BotSleepEmpty;
				TickBotBackfill( immediate: true );
				break;
		}
	}

	private MapTransitionHandoff CaptureMapHandoff( ZMapLoader.ZResolvedMapTarget resolved, bool advanceNextMode, bool isFallback, int fallbackDepth, string fallbackNotice )
	{
		var handoff = new MapTransitionHandoff
		{
			TargetDisplayIdent = resolved.DisplayIdent,
			TargetEngineUri = resolved.EngineTarget,
			TargetWorkshopId = resolved.WorkshopId,
			PreviousWorkingIdent = _lastWorkingMapIdent,
			PreviousWorkingUri = _lastWorkingMapEngineUri,
			ModeId = ModeId,
			NextModeId = NextModeId,
			HomicideSubMode = HomicideSubMode,
			NextHomicideSubMode = _nextHomicideSubMode,
			DefenseSubMode = DefenseSubMode,
			NextDefenseSubMode = _nextDefenseSubMode,
			ApplyNextMode = advanceNextMode,
			IsFallbackAttempt = isFallback,
			FallbackDepth = fallbackDepth,
			FallbackNotice = fallbackNotice ?? ""
		};

		foreach ( var pd in ZPlayerData.All() )
		{
			if ( !pd.IsValid() || pd.IsBot || pd.SteamId == 0 ) continue;
			handoff.Players[pd.SteamId] = new PlayerMapCarryover
			{
				RpName = pd.RpName ?? "",
				PreferredRpName = pd.PreferredRpName ?? "",
				PreferredOutfit = !string.IsNullOrWhiteSpace( pd.PreferredOutfit ) ? pd.PreferredOutfit : (pd.OutfitId ?? ""),
				Karma = pd.Karma,
				IsSpectator = pd.IsSpectator
			};
		}

		// Also preserve any carryover records for players who haven't finished re-entering yet
		foreach ( var kv in _carryoverPlayers )
		{
			if ( !handoff.Players.ContainsKey( kv.Key ) )
				handoff.Players[kv.Key] = kv.Value;
		}

		return handoff;
	}

	private async Task<bool> Server_ChangeMapInternalAsync( string targetMap, bool advanceNextMode, bool isFallback = false, int fallbackDepth = 0, string fallbackNotice = "" )
	{
		if ( !Networking.IsHost || !IsValid || _sceneChangeInFlight ) return false;
		_sceneChangeInFlight = true;
		_mapLoadRecoveryInFlight = true;
		ZMapLoader.IsLoadingMap = true;
		ZMapLoader.LoadingMapTarget = targetMap ?? "";
		ZMapLoader.LoadingStatusText = $"Проверка карты {ZMapLoader.ResolveWorkshopTitle( targetMap )}...";
		ZMapLoader.LastMapLoadError = "";

		try
		{
			var resolved = await ZMapLoader.ResolveMapTargetAsync( targetMap );
			if ( !IsValid || !Networking.IsHost ) return false;

			if ( !resolved.Ok )
			{
				ZMapLoader.LastMapLoadError = resolved.Error;
				Log.Warning( $"[Z-City] Map validation failed for '{targetMap}': {resolved.Error}" );
				BroadcastAnnouncement( resolved.Error, ZNotifyTone.Warn );
				if ( State == ZRoundState.MapVote )
				{
					if ( advanceNextMode )
					{
						ModeId = NextModeId;
						HomicideSubMode = _nextHomicideSubMode;
						DefenseSubMode = _nextDefenseSubMode;
					}
					BeginPreparing( forceFreshMatch: true );
				}
				return false;
			}

			// Already playing on the requested map — restart round cleanly without kicking everyone through a reload
			if ( !isFallback && !ZMapLoader.IsBootstrapScene( Scene ) && ZMapLoader.IsSameMap( resolved.DisplayIdent, CurrentMapName ) )
			{
				if ( advanceNextMode )
				{
					ModeId = NextModeId;
					HomicideSubMode = _nextHomicideSubMode;
					DefenseSubMode = _nextDefenseSubMode;
				}
				RoundCount = 0;
				BroadcastAnnouncement( $"Карта {resolved.Title} уже активна — перезапуск матча.", ZNotifyTone.Info );
				BeginPreparing( forceFreshMatch: true );
				return true;
			}

			ZMapLoader.LoadingMapTarget = resolved.DisplayIdent;
			ZMapLoader.LoadingStatusText = $"Переход на {resolved.Title}...";

			if ( !ZMapLoader.IsBootstrapScene( Scene ) )
				BroadcastAnnouncement( $"Смена карты: {resolved.Title}...", ZNotifyTone.Info );

			_pendingMapHandoff = CaptureMapHandoff( resolved, advanceNextMode, isFallback, fallbackDepth, fallbackNotice );

			// Flush announcement RPC briefly before native Game.ChangeSceneAsync broadcasts LoadSceneBeginMsg
			if ( !ZMapLoader.IsBootstrapScene( Scene ) )
				await Task.DelaySeconds( 0.15f );
			if ( !IsValid || !Networking.IsHost ) return false;

			bool changed = await ZMapLoader.ExecuteNativeSceneChangeAsync( resolved );
			if ( !changed )
			{
				_pendingMapHandoff = null;
				ZMapLoader.LastMapLoadError = $"Не удалось загрузить карту '{resolved.Title}' ({resolved.EngineTarget}).";
				Log.Warning( $"[Z-City] Game.ChangeSceneAsync returned false for '{resolved.EngineTarget}'." );
				if ( IsValid && Networking.IsHost )
				{
					BroadcastAnnouncement( ZMapLoader.LastMapLoadError, ZNotifyTone.Warn );
					if ( State == ZRoundState.MapVote )
						BeginPreparing( forceFreshMatch: true );
				}
				return false;
			}
			return true;
		}
		catch ( Exception ex )
		{
			_pendingMapHandoff = null;
			ZMapLoader.LastMapLoadError = ex.Message;
			Log.Warning( $"[Z-City] Server_ChangeMapInternalAsync('{targetMap}') failed: {ex.Message}" );
			if ( IsValid && Networking.IsHost )
			{
				BroadcastAnnouncement( $"Ошибка смены карты '{targetMap}': {ex.Message}", ZNotifyTone.Warn );
				if ( State == ZRoundState.MapVote )
					BeginPreparing( forceFreshMatch: true );
			}
			return false;
		}
		finally
		{
			_sceneChangeInFlight = false;
			_mapLoadRecoveryInFlight = false;
			ZMapLoader.IsLoadingMap = false;
			ZMapLoader.LoadingMapTarget = "";
			ZMapLoader.LoadingStatusText = "";
		}
	}

	private void Server_RequestLoadMap( string mapName )
	{
		if ( !IsAdminCaller() ) return;
		if ( string.IsNullOrWhiteSpace( mapName ) || _sceneChangeInFlight || ZMapLoader.IsLoadingMap ) return;
		RtvActive = false;
		_rtvQueuedForNextRound = false;
		RtvWinner = "";
		_rtvPendingMap = "";
		_rtvLoadAt = 0f;
		var target = mapName.Trim();
		_ = Server_ChangeMapInternalAsync( target, advanceNextMode: false );
	}

	private void Server_RequestStartRtv() { if ( IsAdminCaller() ) StartRtv( 20f ); }
	private void TriggerOrQueueRtv()
	{
		bool deferToNextRound = State == ZRoundState.Active && ModeId != ZGameModeId.Sandbox;
		if ( deferToNextRound )
		{
			_rtvQueuedForNextRound = true;
			BroadcastAnnouncement( "Enough votes to change the map. RTV will start next round.", ZNotifyTone.Warn );
		}
		else
		{
			_rtvQueuedForNextRound = false;
			StartRtv( 20f );
		}
	}

	private void HandleRtvRequest( Connection caller, ZPlayerData pd )
	{
		if ( caller is null ) return;
		if ( RtvActive )
		{
			ReopenRtvMenuRpc( caller.Id );
			return;
		}
		if ( _rtvQueuedForNextRound )
		{
			pd.ActivePlayer?.ChatNotice( "RTV is already scheduled for the end of this round.", ZNotifyTone.Info );
			return;
		}

		int humans = Math.Max( 1, ZPlayerData.All().Count( p => !p.IsBot ) );
		int req = Math.Max( 1, (int)MathF.Ceiling( humans / 2f ) );

		// Toggle cancel if player already voted (sv_rtv.lua:488-544)
		if ( _rtvCallers.Remove( caller.Id ) )
		{
			RtvVotersCount = _rtvCallers.Count;
			RtvRequiredCount = req;
			if ( pd.ActivePlayer.IsValid() )
				pd.ActivePlayer.ChatNotice( "You canceled your vote for map change.", ZNotifyTone.Info );
			else
				DeliverChatRpc( "System", $"{pd.DisplayName} canceled their map vote ({_rtvCallers.Count}/{req}).", (int)ZChatChannel.System, new Color( 0.85f, 0.85f, 0.9f ), Vector3.Zero, 0f, 0f, 0, 0, false, false, false );
			return;
		}

		_rtvCallers.Add( caller.Id );
		RtvVotersCount = _rtvCallers.Count;
		RtvRequiredCount = req;
		BroadcastAnnouncement( $"{pd.DisplayName} wants to Rock The Vote ({_rtvCallers.Count}/{req})!", ZNotifyTone.Info );
		if ( _rtvCallers.Count >= req )
			TriggerOrQueueRtv();
	}

	private void RebuildRtvVoteCounts()
	{
		var counts = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		foreach ( var v in _rtvBallots.Values ) counts[v] = counts.GetValueOrDefault( v ) + 1;
		RtvVotesJson = Json.Serialize( counts );
		RtvVotersCount = _rtvBallots.Count;
	}

	private static string GetMapFamilyKey( string mapName )
	{
		if ( string.IsNullOrEmpty( mapName ) ) return "";
		return mapName.Contains( "smalltown", StringComparison.OrdinalIgnoreCase ) ? "smalltown" : mapName.ToLowerInvariant();
	}

	private void EnsureRtvHistoryLoaded()
	{
		if ( _rtvHistoryLoaded ) return;
		_rtvHistoryLoaded = true;
		try
		{
			if ( FileSystem.Data.FileExists( "zcity/rtv_played.json" ) )
			{
				var list = FileSystem.Data.ReadJson<List<string>>( "zcity/rtv_played.json" );
				if ( list is not null ) _rtvPlayedMaps.AddRange( list.Where( s => !string.IsNullOrWhiteSpace( s ) ) );
			}
		}
		catch { }
		try
		{
			if ( FileSystem.Data.FileExists( "zcity/rtv_popularity.json" ) )
			{
				var dict = FileSystem.Data.ReadJson<Dictionary<string, int>>( "zcity/rtv_popularity.json" );
				if ( dict is not null )
				{
					foreach ( var kv in dict ) _rtvPopularity[kv.Key] = Math.Clamp( kv.Value, 0, 100 );
				}
			}
		}
		catch { }
	}

	private void RecordRtvMapWinner( string winMap )
	{
		if ( string.IsNullOrWhiteSpace( winMap ) ) return;
		EnsureRtvHistoryLoaded();
		string winFam = GetMapFamilyKey( winMap );

		_rtvPlayedMaps.RemoveAll( m => string.Equals( m, winMap, StringComparison.OrdinalIgnoreCase ) );
		_rtvPlayedMaps.Add( winMap );
		if ( _rtvPlayedMaps.Count > 20 )
		{
			// Keep last 5 + winmap on overflow (sv_rtv.lua:77-82)
			var keep = _rtvPlayedMaps.Skip( Math.Max( 0, _rtvPlayedMaps.Count - 6 ) ).ToList();
			_rtvPlayedMaps.Clear();
			_rtvPlayedMaps.AddRange( keep );
		}

		// Decay unplayed map popularity by -2, boost winner & family by +5 (max 100)
		foreach ( var key in _rtvPopularity.Keys.ToList() )
		{
			if ( string.Equals( key, winMap, StringComparison.OrdinalIgnoreCase ) || GetMapFamilyKey( key ) == winFam )
				continue;
			int nv = _rtvPopularity[key] - 2;
			if ( nv <= 0 ) _rtvPopularity.Remove( key );
			else _rtvPopularity[key] = nv;
		}
		_rtvPopularity[winMap] = Math.Min( 100, _rtvPopularity.GetValueOrDefault( winMap ) + 5 );
		if ( winFam == "smalltown" )
			_rtvPopularity["smalltown"] = Math.Min( 100, _rtvPopularity.GetValueOrDefault( "smalltown" ) + 5 );

		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteJson( "zcity/rtv_played.json", _rtvPlayedMaps );
			FileSystem.Data.WriteJson( "zcity/rtv_popularity.json", _rtvPopularity );
		}
		catch { }
	}

	private bool IsMapRecentlyPlayed( string mapName )
	{
		string fam = GetMapFamilyKey( mapName );
		foreach ( var m in _rtvPlayedMaps )
		{
			if ( string.Equals( m, mapName, StringComparison.OrdinalIgnoreCase ) || GetMapFamilyKey( m ) == fam )
				return true;
		}
		return false;
	}

	private float GetMapSelectionWeight( string mapName )
	{
		int pop = _rtvPopularity.GetValueOrDefault( mapName );
		if ( GetMapFamilyKey( mapName ) == "smalltown" )
			pop = Math.Max( pop, _rtvPopularity.GetValueOrDefault( "smalltown" ) );
		return MathF.Max( 0.05f, 1f - Math.Clamp( pop, 0, 100 ) / 100f );
	}

	private static readonly Dictionary<string, int> RtvPrefixWeights = new( StringComparer.OrdinalIgnoreCase )
	{
		["ttt"] = 18, ["hmcd"] = 19, ["mu"] = 18, ["zs"] = 9, ["tdm"] = 5, ["gm"] = 20, ["ph"] = 11, ["cs"] = 1, ["de"] = 1
	};
	private static readonly HashSet<string> RtvBlacklist = new( StringComparer.OrdinalIgnoreCase )
	{
		"gm_construct", "gm_flatgrass", "gm_altarskforest", "gm_renostruct_v2", "gm_renostruct_v2_night", "gm_city_of_silence", "ttt_hogwarts"
	};

	public void StartRtv( float duration = 20f )
	{
		if ( !Networking.IsHost || RtvActive ) return;
		EnsureRtvHistoryLoaded();
		_rtvQueuedForNextRound = false;
		_rtvCallers.Clear();
		_rtvBallots.Clear();
		_rtvOptions.Clear();
		RtvWinner = "";
		_rtvPendingMap = "";
		_rtvLoadAt = 0f;
		State = ZRoundState.MapVote;

		var allWorkshop = ZMapLoader.GetRtvWorkshopMaps()
			.Where( m => !ZMapLoader.IsSameMap( m, CurrentMapName ) )
			.ToList();
		var unplayed = allWorkshop.Where( m => !IsMapRecentlyPlayed( m ) ).ToList();
		var pool = unplayed.Count >= 4 ? unplayed : allWorkshop;

		var chosen = new List<string>();
		foreach ( var m in pool.OrderByDescending( m => GetMapSelectionWeight( m ) * Game.Random.Float( 0.5f, 1.5f ) ) )
		{
			if ( chosen.Count >= 12 ) break;
			if ( !chosen.Contains( m, StringComparer.OrdinalIgnoreCase ) ) chosen.Add( m );
		}
		if ( chosen.Count == 0 )
			chosen.Add( ZMapLoader.DefaultMapId );
		chosen.Add( "random" );

		_rtvOptions.AddRange( chosen );
		RtvOptionsJson = Json.Serialize( _rtvOptions );
		RtvVotesJson = "{}";
		RtvVotersCount = 0;
		RtvRequiredCount = Math.Max( 1, ZPlayerData.All().Count( p => !p.IsBot ) );
		RtvEndTime = Time.Now + duration;
		RtvActive = true;
		PlayWarningBellRpc( 0.45f );
		BroadcastAnnouncement( "Time to Rock The Vote! Pick the next map.", ZNotifyTone.Warn );
	}

	private void Server_RequestVoteRtv( string mapName )
	{
		if ( !RtvActive || !string.IsNullOrEmpty( RtvWinner ) || Rpc.Caller is null || string.IsNullOrWhiteSpace( mapName ) ) return;
		if ( !_rtvOptions.Contains( mapName, StringComparer.OrdinalIgnoreCase ) ) return;
		if ( _rtvCooldown.TryGetValue( Rpc.Caller.Id, out var next ) && Time.Now < next ) return;
		_rtvCooldown[Rpc.Caller.Id] = Time.Now + 1f;
		_rtvBallots[Rpc.Caller.Id] = mapName;
		RebuildRtvVoteCounts();
	}

	private void TickRtv()
	{
		if ( !RtvActive ) return;
		if ( string.IsNullOrEmpty( RtvWinner ) && Time.Now >= RtvEndTime )
		{
			var counts = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
			foreach ( var v in _rtvBallots.Values ) counts[v] = counts.GetValueOrDefault( v ) + 1;
			int best = 0;
			var tied = new List<string>();
			foreach ( var kv in counts )
			{
				if ( kv.Value > best ) { best = kv.Value; tied.Clear(); tied.Add( kv.Key ); }
				else if ( kv.Value == best && best > 0 ) { tied.Add( kv.Key ); }
			}
			string win = tied.Count > 0 ? Game.Random.FromList( tied ) : "random";
			string resolved = win;
			if ( string.Equals( win, "random", StringComparison.OrdinalIgnoreCase ) )
			{
				var pool = _rtvOptions.Where( x => !string.Equals( x, "random", StringComparison.OrdinalIgnoreCase ) ).ToList();
				resolved = pool.Count > 0 ? Game.Random.FromList( pool ) : ZMapLoader.DefaultMapId;
			}
			RecordRtvMapWinner( resolved );
			RtvWinner = resolved;
			_rtvPendingMap = resolved;
			_rtvLoadAt = Time.Now + 3f;
			PlayWarningBellRpc( 0.55f );
			BroadcastAnnouncement( $"Next map: {ZMapLoader.ResolveWorkshopTitle( resolved )}! Switching in 3s...", ZNotifyTone.Good );
		}
		else if ( _rtvLoadAt > 0f && Time.Now >= _rtvLoadAt )
		{
			var target = _rtvPendingMap;
			_rtvLoadAt = 0f;
			_rtvPendingMap = "";
			RtvActive = false;
			_ = Server_ChangeMapInternalAsync( target, advanceNextMode: true );
		}
	}
	private void Server_RequestAdminHurtSelf( int kind )
	{
		if ( !IsAdminCaller() ) return;
		var ply = ZPlayerData.For( Rpc.Caller )?.ActivePlayer;
		if ( !ply.IsValid() || !ply.Organism.IsValid() || !ply.Organism.Alive ) return;
		var o = ply.Organism;
		if ( o.GodMode )
		{
			ply.ChatNotice( "Disable God Mode first to simulate injuries.", ZNotifyTone.Warn );
			return;
		}
		switch ( kind )
		{
			case 0:
				// Target unarmored left arm so test bleeding works even when wearing ballistic vests
				o.ApplyDamage( new ZDamageRequest { Amount = 18f, Type = ZDamageType.Slash, Position = ply.WorldPosition + Vector3.Up * 42f, HitGroup = ZHitGroup.LeftArm, BoneName = "arm_lower_L", BleedMul = 2.5f, Penetration = 4f, WeaponId = "debug" } );
				if ( o.WoundCount == 0 )
					o.AddWound( 16f, "arm_lower_L", ply.WorldPosition + Vector3.Up * 42f, false, null, ply.WorldRotation.Left );
				ply.ChatNotice( "Simulated bleeding wound.", ZNotifyTone.Warn );
				break;
			case 1:
				if ( !o.LArmArtery )
				{
					o.LArmArtery = true;
					o.AddWound( 6f, "arm_lower_L", ply.WorldPosition + Vector3.Up * 42f, true, "larmartery", ply.WorldRotation.Left );
				}
				ply.ChatNotice( "Simulated LEFT ARM arterial bleed! Apply a tourniquet!", ZNotifyTone.Danger );
				break;
			case 2:
				o.LLeg = 1f;
				o.PainAdd += 25f;
				BroadcastSound3D( ZSounds.BoneCrack, ply.WorldPosition + Vector3.Up * 20f, 0.9f, Game.Random.Float( 0.95f, 1.05f ), 1400f );
				ply.ChatNotice( "Simulated left leg fracture.", ZNotifyTone.Warn );
				break;
			case 3:
				o.LungLPuncture = 1f;
				o.Pneumothorax = MathF.Max( o.Pneumothorax, 0.25f );
				ply.ChatNotice( "Simulated left pneumothorax! Use decompression needle.", ZNotifyTone.Danger );
				break;
		}
	}
	private void Server_RequestRespawn()
	{
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() || pd.IsAlive || pd.IsSpectator || State == ZRoundState.RoundEnd ) return;
		// Z-City DM is Last Man Standing (no mid-round respawn, sv_dm.lua:73-75)
		if ( ModeId == ZGameModeId.Sandbox && ZConVars.AdminToolsEnabled )
		{
			pd.Role = ZRole.Sandbox;
			pd.Team = ZTeam.Neutral;
			pd.PlayerClass = ZPlayerClassId.Default;
			pd.Money = 99999;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
			GiveSandboxLoadout( p, pd.IsBot );
		}
		else if ( State == ZRoundState.Waiting || ModeId == ZGameModeId.Sandbox )
		{
			SpawnWaitingPlayer( pd );
		}
	}

	private void Server_RequestToggleSpectator()
	{
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() ) return;
		pd.IsSpectator = !pd.IsSpectator;
		string notice = pd.IsSpectator ? $"{pd.DisplayName} joined the spectators." : $"{pd.DisplayName} joined the players.";
		DeliverChatRpc( "System", notice, (int)ZChatChannel.Global, new Color( 0.78f, 0.84f, 0.92f ), Vector3.Zero, 0f, 0f, 0, 0, false, false, false );
		if ( pd.IsSpectator )
		{
			if ( pd.ActivePlayer.IsValid() )
				pd.ActivePlayer.Organism?.KillOrganism();
			else if ( Rpc.Caller is not null && !Scene.GetAllComponents<ZSpectator>().Any( s => s.IsValid() && s.Network.Owner == Rpc.Caller ) )
				SpawnSpectator( Rpc.Caller );
		}
		else if ( ModeId == ZGameModeId.Sandbox && ZConVars.AdminToolsEnabled && State != ZRoundState.RoundEnd )
		{
			pd.Role = ZRole.Sandbox;
			pd.Team = ZTeam.Neutral;
			pd.PlayerClass = ZPlayerClassId.Default;
			pd.Money = 99999;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
			GiveSandboxLoadout( p, pd.IsBot );
		}
		else if ( State == ZRoundState.Waiting || (ModeId == ZGameModeId.Sandbox && State != ZRoundState.RoundEnd) )
		{
			SpawnWaitingPlayer( pd );
		}
		else if ( State == ZRoundState.Preparing && Rpc.Caller is not null )
		{
			SpawnClientIntoCurrentMatch( pd, Rpc.Caller, allowActiveLateJoin: false );
		}
	}

	private void Server_RequestUpdateAppearance( string rpName, string outfitId )
	{
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() ) return;
		if ( !string.IsNullOrWhiteSpace( rpName ) )
		{
			var trimmed = rpName.Trim();
			pd.PreferredRpName = trimmed.Substring( 0, Math.Min( trimmed.Length, 24 ) );
			pd.RpName = pd.PreferredRpName;
		}
		if ( !string.IsNullOrWhiteSpace( outfitId ) )
		{
			pd.PreferredOutfit = outfitId;
			pd.OutfitId = outfitId;
		}
		if ( pd.ActivePlayer.IsValid() )
		{
			if ( !string.IsNullOrWhiteSpace( pd.PreferredRpName ) )
				pd.ActivePlayer.RpName = pd.PreferredRpName;
			if ( !string.IsNullOrWhiteSpace( pd.PreferredOutfit ) )
				pd.ActivePlayer.OutfitId = pd.PreferredOutfit;
			pd.ActivePlayer.ClothingRevision++;
			pd.ActivePlayer.RebuildClothing();
		}
	}

	private void Server_RequestBuyShopItem( string entryId, bool preferTraitor = false )
	{
		if ( string.IsNullOrWhiteSpace( entryId ) ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() || !pd.ActivePlayer.IsValid() || pd.ActivePlayer.Organism is not { Alive: true } ) return;

		bool canFree = ModeId == ZGameModeId.Sandbox && IsAdminCaller();
		bool isTraitorShop = ModeId == ZGameModeId.Homicide && pd.Role == ZRole.Traitor;
		ZShopEntry entry = isTraitorShop
			? ZShopDatabase.Entries.FirstOrDefault( e => e.Id == entryId && e.TraitorOnly )
			: canFree
				? (ZShopDatabase.Entries.FirstOrDefault( e => e.Id == entryId && e.TraitorOnly == preferTraitor )
					?? ZShopDatabase.Entries.FirstOrDefault( e => e.Id == entryId ))
				: ZShopDatabase.Entries.FirstOrDefault( e => e.Id == entryId && !e.TraitorOnly );
		if ( entry is null ) return;

		if ( !canFree )
		{
			if ( entry.TraitorOnly && !isTraitorShop ) return;
			if ( !entry.TraitorOnly )
			{
				if ( ModeId is not (ZGameModeId.TDM or ZGameModeId.CStrike) ) return;
				if ( State is not (ZRoundState.Preparing or ZRoundState.Active) || (BuyEndTime > 0f && Time.Now > BuyEndTime) )
				{
					pd.ActivePlayer.ChatNotice( "Buy time has ended!", ZNotifyTone.Warn );
					return;
				}
				if ( !pd.ActivePlayer.IsInBuyZone( this ) )
				{
					pd.ActivePlayer.ChatNotice( "You left the buy zone!", ZNotifyTone.Warn );
					return;
				}
				if ( entry.TeamFilter.HasValue && pd.Team != entry.TeamFilter.Value )
				{
					string teamLabel = entry.TeamFilter.Value == ZTeam.Terrorist ? "Terrorists" : "Counter-Terrorists";
					pd.ActivePlayer.ChatNotice( $"This item is restricted to {teamLabel}.", ZNotifyTone.Warn );
					return;
				}
			}
			if ( pd.Money < entry.Price ) { pd.ActivePlayer.ChatNotice( "Not enough funds!", ZNotifyTone.Warn ); return; }
		}

		bool acquired = false;
		if ( entry.Kind == "weapon" )
		{
			// Exact sv_tdm.lua:230 gives 1 extra magazine in TDM/CStrike Buy Menu; Homicide Traitor Shop gives 0 extra mags
			int extraMags = canFree ? 3 : (isTraitorShop ? 0 : 1);
			var wi = pd.ActivePlayer.Inventory?.Give( entry.Id, extraMags, equip: true );
			acquired = wi is not null;
			if ( acquired && entry.Id == "weapon_p22" && entry.TraitorOnly )
			{
				wi.Suppressed = true;
				pd.ActivePlayer.Inventory.PushSync();
			}
			if ( acquired && entry.Id == "weapon_bloodbag" )
			{
				wi.BloodBagType = ZBloodType.ONeg;
				wi.MedPool = 1f;
				pd.ActivePlayer.Inventory.PushSync();
			}
		}
		else if ( entry.Kind == "gear" && pd.ActivePlayer.Inventory.IsValid() )
		{
			if ( string.Equals( entry.Id, "hg_flashlight", StringComparison.OrdinalIgnoreCase ) )
			{
				pd.ActivePlayer.Inventory.HasFlashlight = true;
				pd.ActivePlayer.Inventory.PushSync();
				acquired = true;
			}
		}
		else if ( entry.Kind == "armor" )
		{
			acquired = pd.ActivePlayer.Armor?.Equip( entry.Id, dropExisting: true ) == true;
		}
		else if ( entry.Kind == "ammo" && pd.ActivePlayer.Inventory.IsValid() )
		{
			int packQty = entry.Amount > 1 ? entry.Amount : 30;
			pd.ActivePlayer.Inventory.AddAmmo( entry.Id, packQty );
			pd.ActivePlayer.Inventory.PushSync();
			acquired = true;
		}
		if ( !acquired ) return;

		if ( !canFree ) pd.Money -= entry.Price;
		pd.ActivePlayer.ChatNotice( $"Acquired {entry.Name}.", ZNotifyTone.Good );
	}
	private void Server_RequestBuyAttachment( string weaponId, string attId )
	{
		if ( string.IsNullOrWhiteSpace( weaponId ) || string.IsNullOrWhiteSpace( attId ) ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() || !pd.ActivePlayer.IsValid() || pd.ActivePlayer.Organism is not { Alive: true } || !pd.ActivePlayer.Inventory.IsValid() ) return;

		bool canFree = ModeId == ZGameModeId.Sandbox && IsAdminCaller();
		if ( !canFree )
		{
			if ( ModeId is not (ZGameModeId.TDM or ZGameModeId.CStrike) ) return;
			if ( State is not (ZRoundState.Preparing or ZRoundState.Active) || (BuyEndTime > 0f && Time.Now > BuyEndTime) )
			{
				pd.ActivePlayer.ChatNotice( "Buy time has ended!", ZNotifyTone.Warn );
				return;
			}
			if ( !pd.ActivePlayer.IsInBuyZone( this ) )
			{
				pd.ActivePlayer.ChatNotice( "You left the buy zone!", ZNotifyTone.Warn );
				return;
			}
		}

		var inv = pd.ActivePlayer.Inventory;
		var wepItem = inv.Items.FirstOrDefault( i => i is not null && string.Equals( i.WeaponId, weaponId, StringComparison.OrdinalIgnoreCase ) );
		if ( wepItem is null )
		{
			pd.ActivePlayer.ChatNotice( "You can't buy this attachment without the weapon.", ZNotifyTone.Warn );
			return;
		}

		if ( string.Equals( wepItem.OpticId, attId, StringComparison.OrdinalIgnoreCase )
			|| string.Equals( wepItem.BarrelId, attId, StringComparison.OrdinalIgnoreCase )
			|| string.Equals( wepItem.GripId, attId, StringComparison.OrdinalIgnoreCase )
			|| string.Equals( wepItem.LaserId, attId, StringComparison.OrdinalIgnoreCase ) )
		{
			return;
		}

		if ( !ZInventory.IsAttachmentCompatible( weaponId, attId, out _ ) )
		{
			pd.ActivePlayer.ChatNotice( "Attachment not compatible.", ZNotifyTone.Warn );
			return;
		}

		int attPrice = ZShopDatabase.GetAttachmentPrice( attId );
		if ( !canFree && pd.Money < attPrice )
		{
			pd.ActivePlayer.ChatNotice( "Not enough money!", ZNotifyTone.Warn );
			return;
		}

		if ( !ZWeaponItem.ApplyAttachmentId( wepItem, attId ) )
		{
			pd.ActivePlayer.ChatNotice( "Attachment not compatible.", ZNotifyTone.Warn );
			return;
		}

		inv.PushSync();
		if ( !canFree ) pd.Money -= attPrice;
		var attDef = ZGModCatalog.GetAttachment( attId );
		pd.ActivePlayer.ChatNotice( $"Mounted {attDef?.Name ?? attId} (-${(canFree ? 0 : attPrice)}).", ZNotifyTone.Good );
	}

	private void Server_RequestAdminGive( string weaponId )
	{
		if ( !IsAdminCaller() || string.IsNullOrWhiteSpace( weaponId ) ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( pd?.ActivePlayer.IsValid() != true || pd.ActivePlayer.Organism is not { Alive: true } || !pd.ActivePlayer.Inventory.IsValid() ) return;
		var def = ZWeaponDatabase.Get( weaponId );
		if ( def is null )
		{
			pd.ActivePlayer.ChatNotice( $"Unknown weapon: {weaponId}", ZNotifyTone.Warn );
			return;
		}
		var inv = pd.ActivePlayer.Inventory;
		bool alreadyHad = inv.HasWeapon( weaponId );
		var item = inv.Give( weaponId, 4, equip: true );
		if ( item is null )
		{
			pd.ActivePlayer.ChatNotice( $"Cannot equip {def.Name} with current class.", ZNotifyTone.Warn );
			return;
		}
		if ( alreadyHad )
		{
			int idx = inv.Items.IndexOf( item );
			if ( idx >= 0 ) inv.SelectIndex( idx );
			string msg = def.IsFirearm
				? $"Refilled ammo for {def.Name}."
				: def.Category == ZWeaponCategory.Grenade
					? $"Stacked {def.Name} (x{item.StackCount})."
					: $"Added {def.Name}.";
			pd.ActivePlayer.ChatNotice( msg, ZNotifyTone.Good );
		}
	}

	private void Server_RequestAdminArmor( string armorId )
	{
		if ( !IsAdminCaller() || string.IsNullOrWhiteSpace( armorId ) ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( pd?.ActivePlayer.IsValid() != true || pd.ActivePlayer.Organism is not { Alive: true } || !pd.ActivePlayer.Armor.IsValid() ) return;
		if ( pd.ActivePlayer.Armor.Equip( armorId, dropExisting: true ) )
		{
			var def = ZArmorDatabase.Get( armorId );
			pd.ActivePlayer.ChatNotice( $"Equipped {def?.Name ?? armorId}.", ZNotifyTone.Good );
		}
		else
		{
			pd.ActivePlayer.ChatNotice( $"Unknown armor: {armorId}", ZNotifyTone.Warn );
		}
	}

	private void Server_RequestAdminAmmo( string ammoType = "", int amount = 120 )
	{
		if ( !IsAdminCaller() ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( pd?.ActivePlayer.IsValid() != true || pd.ActivePlayer.Organism is not { Alive: true } || !pd.ActivePlayer.Inventory.IsValid() ) return;
		var inv = pd.ActivePlayer.Inventory;
		int qty = Math.Clamp( amount, 1, 999 );
		if ( !string.IsNullOrWhiteSpace( ammoType ) )
		{
			inv.AddAmmo( ammoType, qty );
			inv.PushSync();
			pd.ActivePlayer.ChatNotice( $"Added {qty}x {ammoType}.", ZNotifyTone.Good );
			return;
		}
		var activeDef = inv.ActiveDef;
		if ( activeDef is { IsFirearm: true } && !string.IsNullOrEmpty( activeDef.AmmoType ) )
		{
			inv.AddAmmo( activeDef.AmmoType, qty );
			inv.PushSync();
			pd.ActivePlayer.ChatNotice( $"Added {qty}x {activeDef.AmmoType}.", ZNotifyTone.Good );
			return;
		}
		int refilled = 0;
		foreach ( var it in inv.Items )
		{
			var d = ZWeaponDatabase.Get( it.WeaponId );
			if ( d is { IsFirearm: true } && !string.IsNullOrEmpty( d.AmmoType ) )
			{
				inv.AddAmmo( d.AmmoType, qty );
				refilled++;
			}
		}
		if ( refilled > 0 )
		{
			inv.PushSync();
			pd.ActivePlayer.ChatNotice( $"Refilled ammo for {refilled} firearm(s).", ZNotifyTone.Good );
		}
	}

	private void Server_RequestAdminHeal()
	{
		if ( !IsAdminCaller() ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( pd?.ActivePlayer?.Organism.IsValid() == true )
		{
			var ply = pd.ActivePlayer;
			var o = ply.Organism;
			if ( !o.Alive ) return;
			float maxHp = o.MaxHealth;
			float stamRange = o.StaminaRange;
			ZBloodType bloodType = o.BloodType;
			bool superfighter = o.Superfighter;
			bool cantPulse = o.CantCheckPulse;
			bool noFreeze = o.NoFreeze;
			float stamMul = o.StaminaExhaustMul;
			bool isDoc = o.IsDoctor;
			float recoilMul = o.RecoilMul;

			o.ResetOrganism();
			o.MaxHealth = maxHp;
			o.Health = maxHp;
			o.StaminaRange = stamRange;
			o.Stamina = stamRange;
			o.BloodType = bloodType;
			o.Superfighter = superfighter;
			o.CantCheckPulse = cantPulse;
			o.NoFreeze = noFreeze;
			o.StaminaExhaustMul = stamMul;
			o.IsDoctor = isDoc;
			o.RecoilMul = recoilMul;

			pd.IsIncapacitated = false;
			ply.BandagedMask = 0;
			ply.TourniquetMask = 0;
			ply.ApplyAmputationVisuals();
			ply.Fake?.TryExitFake( forced: true );
			ply.ChatNotice( "Full medical restore.", ZNotifyTone.Good );
		}
	}

	private void Server_RequestAdminGod()
	{
		if ( !IsAdminCaller() ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( pd?.ActivePlayer?.Organism.IsValid() == true )
		{
			var org = pd.ActivePlayer.Organism;
			org.GodMode = !org.GodMode;
			if ( org.GodMode ) org.ResetOwnerTinnitus();
			pd.ActivePlayer.ChatNotice( org.GodMode ? "God mode ON" : "God mode OFF", ZNotifyTone.Info );
		}
	}

	private void Server_RequestAdminSetRole( int roleInt )
	{
		if ( !IsAdminCaller() || !Enum.IsDefined( typeof( ZRole ), roleInt ) ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() ) return;
		var role = (ZRole)roleInt;
		pd.Role = role;
		pd.TraitorSubRole = ZTraitorSubRole.Standard;
		pd.Profession = ZProfession.Civilian;
		pd.SubClass = "";
		pd.Team = role switch
		{
			ZRole.Traitor or ZRole.Stalker => ZTeam.Traitor,
			ZRole.Police or ZRole.SWAT or ZRole.NationalGuard => ZTeam.Police,
			ZRole.Terrorist => ZTeam.Terrorist,
			ZRole.Rebel or ZRole.Defender or ZRole.Commander or ZRole.Freeman or ZRole.Grenadier => ZTeam.Rebel,
			ZRole.Combine or ZRole.Metrocop => ZTeam.Combine,
			ZRole.Rioter => ZTeam.Rioter,
			ZRole.Bloodz => ZTeam.Bloodz,
			ZRole.Groove => ZTeam.Groove,
			ZRole.Infected => ZTeam.Infected,
			ZRole.Zombie => ZTeam.Zombie,
			ZRole.Innocent or ZRole.Gunman or ZRole.Sheriff => ZTeam.Innocent,
			_ => ZTeam.Neutral
		};
		var cls = role switch
		{
			ZRole.SWAT => ZPlayerClassId.SWAT,
			ZRole.Police => ZPlayerClassId.Police,
			ZRole.NationalGuard or ZRole.Defender => ZPlayerClassId.NationalGuard,
			ZRole.Terrorist => ZPlayerClassId.Terrorist,
			ZRole.Combine => ZPlayerClassId.Combine,
			ZRole.Metrocop => ZPlayerClassId.Metrocop,
			ZRole.Commander => ZPlayerClassId.CommanderForces,
			ZRole.Rebel or ZRole.Grenadier => ZPlayerClassId.Rebel,
			ZRole.Freeman => ZPlayerClassId.Gordon,
			ZRole.Bloodz => ZPlayerClassId.Bloodz,
			ZRole.Groove => ZPlayerClassId.Groove,
			ZRole.Zombie => ZPlayerClassId.HeadcrabZombie,
			ZRole.Infected => ZPlayerClassId.Furry,
			ZRole.Slugcat => ZPlayerClassId.Slugcat,
			_ => ZPlayerClassId.Default
		};
		pd.PlayerClass = cls;
		if ( role == ZRole.Traitor ) pd.Money = Math.Max( pd.Money, 6 );
		if ( pd.ActivePlayer.IsValid() )
		{
			var ply = pd.ActivePlayer;
			ply.Role = pd.Role;
			ply.Team = pd.Team;
			ply.Armor?.ClearAll();
			if ( cls == ZPlayerClassId.Default )
				ply.OutfitId = string.IsNullOrWhiteSpace( pd.PreferredOutfit ) ? ZAppearanceDatabase.RandomCivilian().Id : pd.PreferredOutfit;
			ply.ApplyClass( cls, pd.Profession );
			if ( role == ZRole.Traitor && !pd.IsBot )
				SendRoleIntro( ply, pd, _traitorWords );
			ply.ChatNotice( $"Role set to {ZMath.RoleTitle( role )}.", ZNotifyTone.Info );
		}
	}

	private void Server_RequestCommanderSupply( int kind )
	{
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() || !pd.ActivePlayer.IsValid() || pd.ActivePlayer.Organism is not { Alive: true } || ModeId != ZGameModeId.Defense || pd.Role != ZRole.Commander ) return;
		int cost = kind == 0 ? 75 : kind == 1 ? 100 : kind == 2 ? 120 : 350;
		if ( CommanderPoints < cost ) { pd.ActivePlayer.ChatNotice( $"Not enough command points ({cost} required).", ZNotifyTone.Warn ); return; }

		if ( kind == 3 )
		{
			// Emergency Reinforcements (350 pts, respawns up to 4 dead defenders, sv_defense_support.lua:338-510)
			var deadDefenders = ZPlayerData.All()
				.Where( p => !p.IsSpectator && p.Team == ZTeam.Rebel && !p.IsAlive )
				.OrderBy( _ => Game.Random.Float() )
				.Take( 4 )
				.ToList();
			if ( deadDefenders.Count == 0 )
			{
				pd.ActivePlayer.ChatNotice( "No fallen defenders to reinforce!", ZNotifyTone.Warn );
				return;
			}
			CommanderPoints -= cost;
			foreach ( var d in deadDefenders )
			{
				d.Role = ZRole.Defender;
				d.Team = ZTeam.Rebel;
				d.PlayerClass = ZPlayerClassId.NationalGuard;
				var rp = SpawnPlayerForData( d, ZSpawnKind.TeamA );
				if ( rp.IsValid() ) EquipDefenseDefender( rp, d, "Soldier" );
			}
			PlayGlobalMountedSoundRpc( "mount://gmod/sound/snd_jack_hmcd_heli2.mp3.vsnd", 0.55f );
			BroadcastAnnouncement( $"EMERGENCY REINFORCEMENTS: {deadDefenders.Count} defender(s) deployed!", ZNotifyTone.Good );
			return;
		}

		CommanderPoints -= cost;
		var pos = pd.ActivePlayer.WorldPosition + pd.ActivePlayer.SyncedEyeAngles.ToRotation().Forward * 60f + Vector3.Up * 20f;
		if ( kind == 0 )
		{
			ZWorldPickup.SpawnWeapon( Scene, ZWeaponItem.Create( "weapon_medkit_sh" ), pos, Vector3.Zero );
			ZWorldPickup.SpawnWeapon( Scene, ZWeaponItem.Create( "weapon_bloodbag" ), pos + Vector3.Right * 18f, Vector3.Zero );
			ZWorldPickup.SpawnWeapon( Scene, ZWeaponItem.Create( "weapon_adrenaline" ), pos + Vector3.Left * 18f, Vector3.Zero );
		}
		else if ( kind == 1 )
		{
			ZWorldPickup.SpawnWeapon( Scene, ZWeaponItem.Create( "weapon_m4a1" ), pos, Vector3.Zero );
			ZWorldPickup.SpawnAmmo( Scene, "5.56x45 mm", 120, pos + Vector3.Right * 18f, Vector3.Zero );
			ZWorldPickup.SpawnAmmo( Scene, "7.62x39 mm", 120, pos + Vector3.Left * 18f, Vector3.Zero );
		}
		else
		{
			ZWorldPickup.SpawnArmor( Scene, "vest4", 0f, pos, Vector3.Zero );
			ZWorldPickup.SpawnArmor( Scene, "helmet1", 0f, pos + Vector3.Right * 20f, Vector3.Zero );
		}
		BroadcastAnnouncement( "Commander supply drop delivered!", ZNotifyTone.Good );
	}
}
