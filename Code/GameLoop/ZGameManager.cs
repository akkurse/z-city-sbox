using Sandbox.Network;

namespace ZCity;

/// <summary>
/// Master networked Z-City round manager, connection listener, guilt/karma tracker,
/// chat router (proximity obfuscation + medical speech corruption + radio + dead),
/// AI bot manager, lighting controller, and admin/shop RPC host.
/// </summary>
public sealed partial class ZGameManager : Component, Component.INetworkListener
{
	public static ZGameManager Current { get; private set; }

	[Sync( SyncFlags.FromHost )] public ZRoundState State { get; set; } = ZRoundState.Waiting;
	[Sync( SyncFlags.FromHost )] public ZGameModeId ModeId { get; set; } = ZGameModeId.Homicide;
	[Sync( SyncFlags.FromHost )] public ZGameModeId NextModeId { get; set; } = ZGameModeId.Homicide;
	[Sync( SyncFlags.FromHost )] public ZHomicideSubMode HomicideSubMode { get; set; } = ZHomicideSubMode.Standard;
	[Sync( SyncFlags.FromHost )] public ZDefenseSubMode DefenseSubMode { get; set; } = ZDefenseSubMode.Standard;
	[Sync( SyncFlags.FromHost )] public ZTimeOfDay TimeOfDay { get; set; } = ZTimeOfDay.OvercastDay;
	[Sync( SyncFlags.FromHost )] public float AmbientTemperature { get; set; } = 16f;
	[Sync( SyncFlags.FromHost )] public float StateEndTime { get; set; }
	[Sync( SyncFlags.FromHost )] public float RoundStartTime { get; set; }
	[Sync( SyncFlags.FromHost )] public float AttackUnlockTime { get; set; }
	[Sync( SyncFlags.FromHost )] public float BuyEndTime { get; set; }
	[Sync( SyncFlags.FromHost )] public float BuyTimeRemaining { get; set; }
	[Sync( SyncFlags.FromHost )] public int RoundCount { get; set; }
	[Sync( SyncFlags.FromHost )] public int CStrikeRoundIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public int WaveNumber { get; set; }
	[Sync( SyncFlags.FromHost )] public float NextWaveAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float CrisisSwatSpawnAt { get; set; }
	[Sync( SyncFlags.FromHost )] public bool PoliceSpawned { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SwatSpawned { get; set; }
	[Sync( SyncFlags.FromHost )] public string WinnerTitle { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string WinnerSubtitle { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string StatusBanner { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string RoundSummaryJson { get; set; } = "[]";
	[Sync( SyncFlags.FromHost )] public Vector3 ZoneCenter { get; set; }
	[Sync( SyncFlags.FromHost )] public float ZoneRadius { get; set; } = 2400f;
	[Sync( SyncFlags.FromHost )] public float DmZoneStartRadius { get; set; } = 2400f;
	[Sync( SyncFlags.FromHost )] public bool DmZoneActive { get; set; }
	[Sync( SyncFlags.FromHost )] public int CommanderPoints { get; set; } = 250;
	[Sync( SyncFlags.FromHost )] public string CurrentMapName { get; set; } = ZMapLoader.DefaultMapId;
	[Sync( SyncFlags.FromHost )] public int CurrentMapGeneration { get; set; } = 1;
	[Sync( SyncFlags.FromHost )] public bool IsNativeSceneMap { get; set; }
	[Sync( SyncFlags.FromHost )] public string SyncedCustomSpawnsJson { get; set; } = "[]";
	[Sync( SyncFlags.FromHost )] public bool RtvActive { get; set; }
	[Sync( SyncFlags.FromHost )] public float RtvEndTime { get; set; }
	[Sync( SyncFlags.FromHost )] public string RtvOptionsJson { get; set; } = "[]";
	[Sync( SyncFlags.FromHost )] public string RtvVotesJson { get; set; } = "{}";
	[Sync( SyncFlags.FromHost )] public string RtvWinner { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public int RtvVotersCount { get; set; }
	[Sync( SyncFlags.FromHost )] public int RtvRequiredCount { get; set; }
	[Sync( SyncFlags.FromHost )] public string SyncedAdminsJson { get; set; } = "[]";
	[Sync( SyncFlags.FromHost )] public string SyncedOwnersJson { get; set; } = "[]";
	[Sync( SyncFlags.FromHost )] public bool HostAuthVerified { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public float HostSimTime { get; set; }

	// Client-side monotonic server simulation clock tracker (aligned to incoming snapshot stream, zero clock-skew)
	private float _lastObservedHostSim;
	private float _lastObservedHostSimAt;
	private float _smoothedSnapDelta = 0.02f;

	public float GetEstimatedRenderedServerTime()
	{
		if ( Networking.IsHost ) return Time.Now;
		if ( _lastObservedHostSim <= 0f ) return 0f;
		float sinceSnap = Math.Clamp( Time.Now - _lastObservedHostSimAt, 0f, 0.25f );
		float interp = Math.Clamp( ZConVars.LagCompInterp, 0f, 0.20f );
		return MathF.Max( 0f, _lastObservedHostSim + sinceSnap - interp );
	}

	private void TrackClientSimClock()
	{
		if ( Networking.IsHost ) return;
		float h = HostSimTime;
		if ( h > 0f && MathF.Abs( h - _lastObservedHostSim ) > 0.0001f )
		{
			if ( _lastObservedHostSimAt > 0f )
			{
				float dt = Time.Now - _lastObservedHostSimAt;
				if ( dt > 0.005f && dt < 0.25f )
					_smoothedSnapDelta = _smoothedSnapDelta * 0.85f + dt * 0.15f;
			}
			_lastObservedHostSim = h;
			_lastObservedHostSimAt = Time.Now;
		}
	}

	public static ulong GetLocalClientSteamId() => GetEffectiveLocalSteamId();

	private static ulong GetEffectiveLocalSteamId()
	{
		// On a client connected to a dedicated server, Connection.Local is the fake LocalConnection whose
		// SteamId resolves to the HOST's (game-server) SteamID, not the local player's SteamID.
		// Always prefer the local Steam client's own SteamID so owner/admin checks work on dedicated servers too.
		ulong realSid = 0;
		try { realSid = (ulong)Sandbox.Utility.Steam.SteamId; } catch { }
		if ( realSid == 0 && Connection.Local is not null && Connection.Local.SteamId > 0 )
			realSid = Connection.Local.SteamId;
		if ( realSid == 0 )
		{
			try { realSid = ZPlayerData.Local?.SteamId ?? 0; } catch { }
		}
		return realSid;
	}

	public static int RtvReopenNonce { get; private set; }
	public const int MinPlayersToStart = 2;

	private static readonly HashSet<ulong> _cachedSyncedOwners = new();
	private static string _cachedSyncedOwnersJson = "[]";
	private static readonly HashSet<ulong> _cachedSyncedAdmins = new();
	private static string _cachedSyncedAdminsJson = "[]";
	public const int ShopAttachmentPrice = 50;
	public const float BuyZoneRadius = 560f; // ~10.7m around player's round spawn point
	public bool IsPlayersFrozen => State == ZRoundState.Preparing && ModeId is ZGameModeId.Homicide or ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.HomicideFear;
	public bool IsAttackLocked => State != ZRoundState.Active || Time.Now < AttackUnlockTime;
	public float TimeRemaining => Math.Max( 0f, StateEndTime - Time.Now );
	public bool IsFearMode => ModeId == ZGameModeId.HomicideFear || (ModeId == ZGameModeId.Homicide && HomicideSubMode == ZHomicideSubMode.Fear);

	public float GetSyncedServerNow()
	{
		if ( Networking.IsHost ) return Time.Now;
		if ( _lastObservedHostSim > 0f )
			return _lastObservedHostSim + Math.Clamp( Time.Now - _lastObservedHostSimAt, 0f, 0.5f );
		return HostSimTime > 0f ? HostSimTime : Time.Now;
	}

	public float BuySecondsRemaining
	{
		get
		{
			if ( ModeId is not (ZGameModeId.TDM or ZGameModeId.CStrike) ) return 0f;
			if ( State is not (ZRoundState.Preparing or ZRoundState.Active) ) return 0f;
			if ( BuyEndTime <= 0f ) return MathF.Max( 0f, BuyTimeRemaining );
			if ( Networking.IsHost || _lastObservedHostSim > 0f || HostSimTime > 0f )
				return MathF.Max( 0f, BuyEndTime - GetSyncedServerNow() );
			return MathF.Max( 0f, BuyTimeRemaining );
		}
	}

	public bool IsBuyWindowOpen => ModeId is ZGameModeId.TDM or ZGameModeId.CStrike
		&& (State == ZRoundState.Preparing || (State == ZRoundState.Active && BuySecondsRemaining > 0.05f));

	private GameObject _dmZoneGo;
	private GameObject _dmZoneWallGo;
	private ModelRenderer _dmZoneMr;
	private LineRenderer _dmZoneRingLow;
	private LineRenderer _dmZoneRingHigh;
	private readonly List<Vector3> _dmRingPtsLow = new( 50 );
	private readonly List<Vector3> _dmRingPtsHigh = new( 50 );
	private static Model _dmZoneCylinderModel;
	private static Material _dmZoneWallMat;
	private ZTimeOfDay _appliedTod = (ZTimeOfDay)(-1);
	private ZGameModeId _appliedMode = (ZGameModeId)(-1);
	private string _appliedMap = "";
	private string _origMapName = "";
	private Color _origSunColor;
	private Color _origSunSky;
	private Rotation _origSunRot = Rotation.Identity;
	private bool _origSunShadows = true;
	private bool _hasOrigSun;
	private Material _origSkyMat;
	private Color _origSkyTint = Color.White;
	private bool _hasOrigSky;
	private Color _origAmbColor;
	private bool _hasOrigAmb;
	private Color _origEnvTint = Color.White;
	private bool _hasOrigEnv;
	private readonly Dictionary<Guid, Color> _origPointColors = new();
	// Precomputed unit circle LUT for DrawDmZoneRing (0 trig calls per frame)
	private static readonly float[] DmRingCos = BuildRingLut( true );
	private static readonly float[] DmRingSin = BuildRingLut( false );
	private static float[] BuildRingLut( bool isCos )
	{
		const int segs = 48;
		var arr = new float[segs + 1];
		for ( int i = 0; i <= segs; i++ )
		{
			float a = i * MathF.PI * 2f / segs;
			arr[i] = isCos ? MathF.Cos( a ) : MathF.Sin( a );
		}
		return arr;
	}
	public static bool IsOwnerAdmin( Connection conn ) => conn is not null && IsOwnerAdminSteamId( conn.SteamId );
	public static bool IsOwnerAdminSteamId( ulong steamId )
	{
		if ( steamId == 0 ) return false;
		var gm = Current;
		string json = gm.IsValid() ? (gm.SyncedOwnersJson ?? "[]") : "[]";
		if ( !string.Equals( json, _cachedSyncedOwnersJson, StringComparison.Ordinal ) )
		{
			_cachedSyncedOwnersJson = json;
			_cachedSyncedOwners.Clear();
			try
			{
				var arr = System.Text.Json.JsonSerializer.Deserialize<List<ulong>>( json );
				if ( arr is not null )
				{
					for ( int i = 0; i < arr.Count; i++ )
						if ( arr[i] > 0 ) _cachedSyncedOwners.Add( arr[i] );
				}
			}
			catch { }
		}
		return _cachedSyncedOwners.Contains( steamId );
	}

	public static bool IsGrantedAdminSteamId( ulong steamId )
	{
		if ( steamId == 0 ) return false;
		var gm = Current;
		string json = gm.IsValid() ? (gm.SyncedAdminsJson ?? "[]") : "[]";
		if ( !string.Equals( json, _cachedSyncedAdminsJson, StringComparison.Ordinal ) )
		{
			_cachedSyncedAdminsJson = json;
			_cachedSyncedAdmins.Clear();
			try
			{
				var arr = System.Text.Json.JsonSerializer.Deserialize<List<ulong>>( json );
				if ( arr is not null )
				{
					for ( int i = 0; i < arr.Count; i++ )
						if ( arr[i] > 0 ) _cachedSyncedAdmins.Add( arr[i] );
				}
			}
			catch { }
		}
		return _cachedSyncedAdmins.Contains( steamId );
	}

	public static bool IsGrantedAdmin( Connection conn ) => conn is not null && IsGrantedAdminSteamId( conn.SteamId );

	/// <summary>
	/// SuperAdmin (server Host or project Owner) — the only users allowed to grant or revoke admin permissions.
	/// </summary>
	public static bool IsLocalSuperAdmin()
	{
		if ( !ZConVars.AdminToolsEnabled ) return false;
		if ( Networking.IsHost ) return true;
		ulong sid = GetEffectiveLocalSteamId();
		return IsOwnerAdminSteamId( sid );
	}
	/// <summary>
	/// Whether admin/sandbox controls &amp; host debug overlays are visible in the local UI.
	/// True for the server Host, allowlisted owner admin, or explicitly granted admins when zcity_admin_tools = 1; ALWAYS false for normal players.
	/// </summary>
	public static bool IsAdminUiAllowed()
	{
		if ( !ZConVars.AdminToolsEnabled ) return false;
		if ( Networking.IsHost ) return true;
		ulong sid = GetEffectiveLocalSteamId();
		return IsOwnerAdminSteamId( sid ) || IsGrantedAdminSteamId( sid );
	}

	protected override void OnAwake()
	{
		Current = this;
		ApplySourcePhysicsGravity();
		DisableRealtimeEnvmapProbes();
		_ = ZGModContent.InitializeAsync();
	}

	public void ApplySourcePhysicsGravity()
	{
		if ( Scene.IsValid() && Scene.PhysicsWorld is not null )
			Scene.PhysicsWorld.Gravity = Vector3.Down * 600f; // Exact Source 1 sv_gravity = 600 (s&box default is 850)
	}

	protected override void OnStart()
	{
		Current = this;
		ApplySourcePhysicsGravity();
		ZNotify.ClearAll();

		if ( !GetComponent<ZDynamicMusic>().IsValid() ) AddComponent<ZDynamicMusic>();
		if ( !GetComponent<ZMapLoader>().IsValid() ) AddComponent<ZMapLoader>();
		if ( !GetComponent<ZHostDebugOverlay>().IsValid() ) AddComponent<ZHostDebugOverlay>();
		ApplyTimeOfDayVisuals();

		Server_OnStart();
	}

	protected override void OnDestroy()
	{
		DestroyDmZoneVisuals();
		_origPointColors.Clear();
		_origSkyMat = null;
		Server_OnDestroy();
		if ( Current == this )
		{
			Current = null;
			ZPlayer.ClearRoleIntro( stopAudio: true );
			ZPlayer.LootMenuOpen = false;
			ZPlayer.LootingIsBody = false;
			ZPlayer.LootingTarget = null;
			ZPlayer.LootingItems.Clear();
			ZPlayer.LootingTitle = "";
			ZPlayer.ActiveBombKeypad = null;
			ZCorpse.ClearAll();
			ZWeaponController.ClearStaticPools();
		}
	}

	public void OnActive( Connection channel )
	{
		Server_OnActive( channel );
	}

	public void OnDisconnected( Connection channel )
	{
		Server_OnDisconnected( channel );
	}

	protected override void OnFixedUpdate()
	{
		Server_OnFixedUpdate();
	}

	protected override void OnUpdate()
	{
		TrackClientSimClock();
		if ( Networking.IsHost && !HostAuthVerified ) HostAuthVerified = true;

		if ( !ZMapLoader.IsLoadingMap && !ZMapLoader.IsBootstrapScene( Scene )
			&& (_appliedTod != TimeOfDay || _appliedMode != ModeId || !string.Equals( _appliedMap, CurrentMapName, StringComparison.OrdinalIgnoreCase )) )
			ApplyTimeOfDayVisuals();
		if ( !Application.IsDedicatedServer )
			UpdateDmZoneVisuals();

		Server_OnUpdate();
	}

	private static Model GetOrCreateDmZoneModel()
	{
		if ( _dmZoneCylinderModel is not null && !_dmZoneCylinderModel.IsError )
			return _dmZoneCylinderModel;

		try
		{
			if ( _dmZoneWallMat is null || !_dmZoneWallMat.IsValid )
			{
				var baseTrans = Material.Load( "materials/dev/primary_white_trans.vmat" );
				if ( baseTrans is not null && baseTrans.IsValid )
				{
					var mat = baseTrans.CreateCopy( "zcity_dm_zone_wall" );
					if ( mat is not null && mat.IsValid )
					{
						mat.Set( "g_flOpacityScale", 0.26f );
						_dmZoneWallMat = mat;
					}
				}
				_dmZoneWallMat ??= Material.Load( "materials/dev/primary_white_trans.vmat" )
					?? Material.Load( "materials/default/white.vmat" );
			}

			const int segs = 48;
			const float halfH = 6000f;
			var verts = new List<SimpleVertex>( (segs + 1) * 4 );
			var indices = new List<int>( segs * 12 );

			// Outer cylinder surface (visible from outside the zone)
			for ( int i = 0; i <= segs; i++ )
			{
				float u = (float)i / segs;
				float cx = DmRingCos[i];
				float sy = DmRingSin[i];
				var nrm = new Vector3( cx, sy, 0f );
				var tan = new Vector3( -sy, cx, 0f );
				verts.Add( new SimpleVertex( new Vector3( cx, sy, -halfH ), nrm, tan, new Vector2( u * 16f, 0f ) ) );
				verts.Add( new SimpleVertex( new Vector3( cx, sy, halfH ), nrm, tan, new Vector2( u * 16f, 8f ) ) );
			}
			for ( int i = 0; i < segs; i++ )
			{
				int b = i * 2;
				indices.Add( b );
				indices.Add( b + 2 );
				indices.Add( b + 1 );
				indices.Add( b + 1 );
				indices.Add( b + 2 );
				indices.Add( b + 3 );
			}

			// Inner cylinder surface (reversed winding so barrier is clearly visible from inside the zone)
			int innerOff = verts.Count;
			for ( int i = 0; i <= segs; i++ )
			{
				float u = (float)i / segs;
				float cx = DmRingCos[i];
				float sy = DmRingSin[i];
				var nrm = new Vector3( -cx, -sy, 0f );
				var tan = new Vector3( sy, -cx, 0f );
				verts.Add( new SimpleVertex( new Vector3( cx, sy, -halfH ), nrm, tan, new Vector2( u * 16f, 0f ) ) );
				verts.Add( new SimpleVertex( new Vector3( cx, sy, halfH ), nrm, tan, new Vector2( u * 16f, 8f ) ) );
			}
			for ( int i = 0; i < segs; i++ )
			{
				int b = innerOff + i * 2;
				indices.Add( b );
				indices.Add( b + 1 );
				indices.Add( b + 2 );
				indices.Add( b + 1 );
				indices.Add( b + 3 );
				indices.Add( b + 2 );
			}

			var mesh = new Mesh( _dmZoneWallMat );
			mesh.CreateVertexBuffer<SimpleVertex>( verts.Count, SimpleVertex.Layout, verts );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = new BBox( new Vector3( -1.05f, -1.05f, -halfH ), new Vector3( 1.05f, 1.05f, halfH ) );
			_dmZoneCylinderModel = Model.Builder.AddMesh( mesh ).Create();
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Z-City] Failed to build DM zone mesh: {ex.Message}" );
		}
		return _dmZoneCylinderModel;
	}

	private void DestroyDmZoneVisuals()
	{
		if ( _dmZoneGo.IsValid() ) _dmZoneGo.Destroy();
		_dmZoneGo = null;
		_dmZoneWallGo = null;
		_dmZoneMr = null;
		_dmZoneRingLow = null;
		_dmZoneRingHigh = null;
	}

	private void UpdateDmZoneVisuals()
	{
		bool show = ModeId == ZGameModeId.DM && State == ZRoundState.Active && DmZoneActive && ZoneRadius > 5f && Scene.IsValid();
		if ( !show )
		{
			if ( _dmZoneGo.IsValid() )
				DestroyDmZoneVisuals();
			return;
		}

		float r = MathF.Max( ZoneRadius, 20f );
		var c = ZoneCenter;
		float pulse = 0.86f + 0.14f * MathF.Sin( Time.Now * 3.2f );

		if ( !_dmZoneGo.IsValid() )
		{
			_dmZoneGo = new GameObject( true, "DM_ZoneBarrier" )
			{
				NetworkMode = NetworkMode.Never,
				Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved
			};
			_dmZoneGo.Tags.Add( "effect" );

			var wallMdl = GetOrCreateDmZoneModel();
			if ( wallMdl is not null && !wallMdl.IsError )
			{
				_dmZoneWallGo = new GameObject( true, "DM_ZoneWall" )
				{
					Parent = _dmZoneGo,
					NetworkMode = NetworkMode.Never,
					Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved
				};
				_dmZoneWallGo.Tags.Add( "effect" );
				_dmZoneMr = _dmZoneWallGo.AddComponent<ModelRenderer>();
				_dmZoneMr.Model = wallMdl;
				_dmZoneMr.RenderType = ModelRenderer.ShadowRenderType.Off;
				_dmZoneMr.Tint = new Color( 0.96f, 0.14f, 0.08f, 0.28f );
			}

			var lowGo = new GameObject( true, "DM_ZoneRingLow" )
			{
				Parent = _dmZoneGo,
				NetworkMode = NetworkMode.Never,
				Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved
			};
			lowGo.Tags.Add( "effect" );
			_dmZoneRingLow = lowGo.AddComponent<LineRenderer>();
			_dmZoneRingLow.UseVectorPoints = true;
			_dmZoneRingLow.Additive = true;
			_dmZoneRingLow.Lighting = false;
			_dmZoneRingLow.CastShadows = false;
			_dmZoneRingLow.Width = 4.5f;

			var highGo = new GameObject( true, "DM_ZoneRingHigh" )
			{
				Parent = _dmZoneGo,
				NetworkMode = NetworkMode.Never,
				Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved
			};
			highGo.Tags.Add( "effect" );
			_dmZoneRingHigh = highGo.AddComponent<LineRenderer>();
			_dmZoneRingHigh.UseVectorPoints = true;
			_dmZoneRingHigh.Additive = true;
			_dmZoneRingHigh.Lighting = false;
			_dmZoneRingHigh.CastShadows = false;
			_dmZoneRingHigh.Width = 2.5f;
		}

		// Keep root at unit scale so LineRenderer rings use exact world coordinates/width; scale only the cylinder wall child
		_dmZoneGo.WorldPosition = Vector3.Zero;
		_dmZoneGo.WorldRotation = Rotation.Identity;
		_dmZoneGo.WorldScale = Vector3.One;
		if ( _dmZoneWallGo.IsValid() )
		{
			_dmZoneWallGo.WorldPosition = c;
			_dmZoneWallGo.WorldRotation = Rotation.Identity;
			_dmZoneWallGo.WorldScale = new Vector3( r, r, 1f );
		}

		var camPos = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition
			: (ZPlayer.Local.IsValid() ? ZPlayer.Local.WorldPosition : c);
		float flatDist = camPos.WithZ( 0f ).Distance( c.WithZ( 0f ) );
		bool outside = flatDist > r;

		if ( _dmZoneMr.IsValid() )
		{
			float alpha = outside ? (0.34f * pulse) : (0.22f * pulse);
			_dmZoneMr.Tint = new Color( 0.98f, outside ? 0.10f : 0.18f, 0.08f, alpha );
		}

		// Keep crisp glowing rings hovering near viewer elevation so perimeter is unmistakable on any floor/rooftop
		float refZ = ZPlayer.Local.IsValid() ? ZPlayer.Local.WorldPosition.z : c.z;
		float lowZ = refZ + 14f;
		float highZ = refZ + 96f;
		const int segs = 48;
		_dmRingPtsLow.Clear();
		_dmRingPtsHigh.Clear();
		for ( int i = 0; i <= segs; i++ )
		{
			float px = c.x + DmRingCos[i] * r;
			float py = c.y + DmRingSin[i] * r;
			_dmRingPtsLow.Add( new Vector3( px, py, lowZ ) );
			_dmRingPtsHigh.Add( new Vector3( px, py, highZ ) );
		}
		if ( _dmZoneRingLow.IsValid() )
		{
			_dmZoneRingLow.Color = new Color( 1f, 0.22f, 0.12f, (outside ? 0.95f : 0.78f) * pulse );
			_dmZoneRingLow.VectorPoints = _dmRingPtsLow;
		}
		if ( _dmZoneRingHigh.IsValid() )
		{
			_dmZoneRingHigh.Color = new Color( 1f, 0.28f, 0.14f, (outside ? 0.65f : 0.42f) * pulse );
			_dmZoneRingHigh.VectorPoints = _dmRingPtsHigh;
		}
	}
	private Texture ResolveSafeEnvCubemap( Material skyMat )
	{
		return skyMat?.FirstTexture
			?? skyMat?.GetTexture( "SkyTexture" )
			?? Material.Load( ZModels.SkyOvercast )?.FirstTexture
			?? Texture.Load( "textures/cubemaps/default2.vtex" );
	}

	/// <summary>
	/// Prevents Borealis Vulkan GPU crash ("Cube capture face 4 color" / Device lost WRITE_INVALID on GTX 1660 SUPER)
	/// by converting any Realtime EnvmapProbe to CustomTexture using a precompiled skybox cubemap before first render.
	/// </summary>
	private void DisableRealtimeEnvmapProbes( Material skyMat = null )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var cube = ResolveSafeEnvCubemap( skyMat );
		foreach ( var ep in Scene.GetAllComponents<EnvmapProbe>() )
		{
			if ( !ep.IsValid() ) continue;
			if ( ep.Mode == EnvmapProbe.EnvmapProbeMode.Realtime || (ep.Mode == EnvmapProbe.EnvmapProbeMode.CustomTexture && ep.Texture is null) )
			{
				if ( cube is not null )
				{
					ep.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
					ep.Texture = cube;
				}
				else
				{
					ep.Enabled = false;
				}
			}
			ep.RenderExcludeTags.Add( "player" );
			ep.RenderExcludeTags.Add( "localweapon" );
			ep.RenderExcludeTags.Add( "localplayerbody" );
		}
	}

	public void RefreshTimeOfDayVisuals( bool resetMapSnapshot = false )
	{
		if ( resetMapSnapshot )
		{
			_origMapName = "";
			_hasOrigSun = false;
			_hasOrigSky = false;
			_hasOrigAmb = false;
			_hasOrigEnv = false;
			_origSkyMat = null;
			// Do NOT clear _origPointColors here: zcity_block PointLight GUIDs persist across map switches,
			// so keeping their initial authored colors prevents compound whScale/aptScale dimming on return.
		}
		_appliedTod = (ZTimeOfDay)(-1);
		_appliedMode = (ZGameModeId)(-1);
		_appliedMap = "";
		ApplyTimeOfDayVisuals();
	}

	private void ApplyTimeOfDayVisuals()
	{
		_appliedTod = TimeOfDay;
		_appliedMode = ModeId;
		_appliedMap = CurrentMapName ?? "";
		if ( !Scene.IsValid() ) return;

		var sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( x => x.IsValid() && x.Active );
		var sky = Scene.GetAllComponents<SkyBox2D>().FirstOrDefault( x => x.IsValid() && x.Active );
		var amb = Scene.GetAllComponents<AmbientLight>().FirstOrDefault( x => x.IsValid() && x.Active );
#pragma warning disable CS0618
		// CRITICAL: Scene.GetAllComponents<T>() skips disabled components in s&box!
		// Scan enabled GameObjects with GetComponent<GradientFog>(true) so OvercastDay's fog.Enabled = false never hides it on Sunrise/Dusk/Night/DarkFog.
		GradientFog fog = null;
		foreach ( var go in Scene.GetAllObjects( true ) )
		{
			if ( !go.IsValid() || !go.Active ) continue;
			var gf = go.GetComponent<GradientFog>( true );
			if ( gf.IsValid() ) { fog = gf; break; }
		}
#pragma warning restore CS0618
		bool isBuiltIn = string.Equals( CurrentMapName, "zcity_block", StringComparison.OrdinalIgnoreCase );

		// Snapshot native daylight lighting on mounted GMod BSP maps so returning to OvercastDay restores it cleanly
		if ( !isBuiltIn && !string.Equals( _origMapName, CurrentMapName, StringComparison.OrdinalIgnoreCase ) )
		{
			_origMapName = CurrentMapName ?? "";
			_hasOrigSun = sun.IsValid();
			if ( _hasOrigSun ) { _origSunColor = sun.LightColor; _origSunSky = sun.SkyColor; _origSunRot = sun.WorldRotation; _origSunShadows = sun.Shadows; }
			_hasOrigSky = sky.IsValid();
			if ( _hasOrigSky ) { _origSkyMat = sky.SkyMaterial; _origSkyTint = sky.Tint; }
			_hasOrigAmb = amb.IsValid();
			if ( _hasOrigAmb ) { _origAmbColor = amb.Color; }
			var firstProbe = Scene.GetAllComponents<EnvmapProbe>().FirstOrDefault( x => x.IsValid() && x.Active );
			_hasOrigEnv = firstProbe.IsValid();
			if ( _hasOrigEnv ) { _origEnvTint = firstProbe.TintColor; }
		}

		string skyPath = TimeOfDay switch
		{
			ZTimeOfDay.Sunrise or ZTimeOfDay.Dusk => ZModels.SkySunrise,
			ZTimeOfDay.Night or ZTimeOfDay.DarkFog => ZModels.SkyDark,
			_ => ZModels.SkyOvercast
		};
		var todSkyMat = Material.Load( skyPath );
		// Always use verified s&box HDR sky cubemap for EnvmapProbe.Texture (never imported Source 1 BSP sky FirstTexture)
		var envCube = ResolveSafeEnvCubemap( todSkyMat );

		// Keep a safe CustomTexture fallback EnvmapProbe (NEVER Mode = Realtime — crashes Vulkan Cube capture face 4!)
		if ( !Application.IsDedicatedServer && !Scene.GetAllComponents<EnvmapProbe>().Any( x => x.IsValid() && x.Active ) && envCube is not null )
		{
			var envGo = new GameObject( true, "ZFallbackEnvmap" ) { NetworkMode = NetworkMode.Never };
			envGo.WorldPosition = new Vector3( 0f, 0f, 200f );
			var env = envGo.AddComponent<EnvmapProbe>();
			env.Bounds = BBox.FromPositionAndSize( Vector3.Zero, new Vector3( 16000f, 16000f, 6000f ) );
			env.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
			env.Texture = envCube;
			env.TintColor = new Color( 0.75f, 0.78f, 0.82f );
			env.Priority = -10;
			env.RenderExcludeTags.Add( "player" );
			env.RenderExcludeTags.Add( "localweapon" );
			env.RenderExcludeTags.Add( "localplayerbody" );
		}

		// Convert any Realtime probes to CustomTexture and update sky cubemap + tint per TimeOfDay
		DisableRealtimeEnvmapProbes( todSkyMat );
		foreach ( var ep in Scene.GetAllComponents<EnvmapProbe>() )
		{
			if ( !ep.IsValid() || !ep.Active ) continue;
			if ( ep.Mode == EnvmapProbe.EnvmapProbeMode.CustomTexture && envCube is not null )
				ep.Texture = envCube;
			ep.TintColor = TimeOfDay switch
			{
				ZTimeOfDay.OvercastDay => isBuiltIn ? new Color( 0.75f, 0.78f, 0.82f ) : (_hasOrigEnv ? _origEnvTint : new Color( 0.75f, 0.78f, 0.82f )),
				ZTimeOfDay.Sunrise => new Color( 0.64f, 0.58f, 0.56f ),
				ZTimeOfDay.Dusk => new Color( 0.42f, 0.36f, 0.40f ),
				ZTimeOfDay.Night => new Color( 0.12f, 0.15f, 0.22f ),
				ZTimeOfDay.DarkFog => new Color( 0.05f, 0.06f, 0.08f ),
				_ => new Color( 0.75f, 0.78f, 0.82f )
			};
		}

		if ( isBuiltIn )
		{
			float whScale = TimeOfDay switch
			{
				ZTimeOfDay.OvercastDay or ZTimeOfDay.Sunrise => 0.55f,
				ZTimeOfDay.Dusk or ZTimeOfDay.Night => 0.80f,
				ZTimeOfDay.DarkFog => 0.14f,
				_ => 0.55f
			};
			float aptScale = TimeOfDay switch
			{
				ZTimeOfDay.OvercastDay => 0.60f,
				ZTimeOfDay.Sunrise => 0.65f,
				ZTimeOfDay.Dusk => 0.85f,
				ZTimeOfDay.Night => 0.75f,
				ZTimeOfDay.DarkFog => 0.12f,
				_ => 0.60f
			};

			// Scan active GameObjects with GetComponent<PointLight>(true) so previously disabled lights (L_Yard_*, L_SiteA/B, L_Wh_2/4) re-enable cleanly!
			foreach ( var go in Scene.GetAllObjects( true ) )
			{
				if ( !go.IsValid() || !go.Active ) continue;
				var pl = go.GetComponent<PointLight>( true );
				if ( !pl.IsValid() ) continue;
				// CRITICAL ENGINE RULE: Keep PointLight.Shadows = false on all point lights (prevents GTX 1660 SUPER VRAM crash)
				pl.Shadows = false;
				var id = pl.GameObject.Id;
				if ( !_origPointColors.TryGetValue( id, out var origCol ) )
				{
					origCol = pl.LightColor;
					_origPointColors[id] = origCol;
				}
				var n = pl.GameObject?.Name ?? "";
				if ( n.Equals( "L_SiteA", StringComparison.OrdinalIgnoreCase ) || n.Equals( "L_SiteB", StringComparison.OrdinalIgnoreCase ) )
				{
					if ( ModeId != ZGameModeId.CStrike )
					{
						pl.Enabled = false;
					}
					else
					{
						pl.Enabled = true;
						pl.Radius = 90f;
						pl.Attenuation = 2.8f;
						pl.LightColor = new Color( 0.45f, 0.10f, 0.08f );
					}
				}
				else if ( n.StartsWith( "L_Yard_", StringComparison.OrdinalIgnoreCase ) )
				{
					if ( TimeOfDay is ZTimeOfDay.Dusk or ZTimeOfDay.Night )
					{
						pl.Enabled = true;
						pl.Radius = 380f;
						pl.Attenuation = 2.2f;
						pl.LightColor = origCol;
					}
					else
					{
						pl.Enabled = false;
					}
				}
				else if ( n.StartsWith( "L_Wh_", StringComparison.OrdinalIgnoreCase ) )
				{
					pl.Radius = 260f;
					pl.Attenuation = 2.2f;
					if ( TimeOfDay == ZTimeOfDay.DarkFog && (n.Equals( "L_Wh_2", StringComparison.OrdinalIgnoreCase ) || n.Equals( "L_Wh_4", StringComparison.OrdinalIgnoreCase )) )
					{
						pl.Enabled = false;
					}
					else
					{
						pl.Enabled = true;
						pl.LightColor = origCol * whScale;
					}
				}
				else if ( n.StartsWith( "L_Apt_", StringComparison.OrdinalIgnoreCase ) || n.StartsWith( "L_Clinic", StringComparison.OrdinalIgnoreCase ) )
				{
					pl.Enabled = true;
					if ( n.Equals( "L_Apt_Bath", StringComparison.OrdinalIgnoreCase ) || n.Equals( "L_Apt_Bed", StringComparison.OrdinalIgnoreCase ) )
					{
						pl.Radius = 175f;
						pl.Attenuation = 2.6f;
					}
					else if ( n.Equals( "L_Apt_Kitchen", StringComparison.OrdinalIgnoreCase ) || n.Equals( "L_Apt_Lobby", StringComparison.OrdinalIgnoreCase ) || n.Equals( "L_Apt_F2_Land", StringComparison.OrdinalIgnoreCase ) )
					{
						pl.Radius = 205f;
						pl.Attenuation = 2.5f;
					}
					else
					{
						pl.Radius = 235f;
						pl.Attenuation = 2.4f;
					}
					pl.LightColor = origCol * aptScale;
				}
			}
		}

		switch ( TimeOfDay )
		{
			case ZTimeOfDay.OvercastDay:
				// Grounded Source contrast: crisp shadowed directional sun + cool sky fill + low ambient (never fullbright wash!)
				if ( isBuiltIn )
				{
					if ( sun.IsValid() )
					{
						sun.Shadows = true;
						sun.WorldRotation = new Angles( 52f, 132f, 0f ).ToRotation();
						sun.LightColor = new Color( 1.0f, 0.96f, 0.90f ) * 3.1f;
						sun.SkyColor = new Color( 0.24f, 0.29f, 0.37f );
					}
					if ( sky.IsValid() ) { sky.SkyMaterial = todSkyMat; sky.Tint = new Color( 0.88f, 0.90f, 0.94f ); }
					if ( amb.IsValid() ) amb.Color = new Color( 0.05f, 0.06f, 0.08f );
				}
				else
				{
					if ( sun.IsValid() && _hasOrigSun ) { sun.Shadows = _origSunShadows; sun.WorldRotation = _origSunRot; sun.LightColor = _origSunColor; sun.SkyColor = _origSunSky; }
					if ( sky.IsValid() && _hasOrigSky ) { sky.SkyMaterial = _origSkyMat; sky.Tint = _origSkyTint; }
					if ( amb.IsValid() && _hasOrigAmb ) { amb.Color = _origAmbColor; }
				}
				if ( fog.IsValid() ) fog.Enabled = false;
				break;
			case ZTimeOfDay.Sunrise:
				if ( fog.IsValid() ) fog.Enabled = true;
				if ( sun.IsValid() ) { sun.Shadows = true; sun.WorldRotation = new Angles( 18f, 65f, 0f ).ToRotation(); sun.LightColor = new Color( 1.0f, 0.78f, 0.54f ) * 2.4f; sun.SkyColor = new Color( 0.24f, 0.28f, 0.40f ); }
				if ( sky.IsValid() ) { sky.SkyMaterial = todSkyMat; sky.Tint = new Color( 0.96f, 0.84f, 0.76f ); }
				if ( amb.IsValid() ) amb.Color = new Color( 0.055f, 0.058f, 0.075f );
				if ( fog.IsValid() ) { fog.StartDistance = 700f; fog.EndDistance = 4200f; fog.Color = new Color( 0.36f, 0.31f, 0.30f, 0.32f ); }
				break;
			case ZTimeOfDay.Dusk:
				if ( fog.IsValid() ) fog.Enabled = true;
				if ( sun.IsValid() ) { sun.Shadows = true; sun.WorldRotation = new Angles( 16f, -125f, 0f ).ToRotation(); sun.LightColor = new Color( 0.98f, 0.54f, 0.32f ) * 1.65f; sun.SkyColor = new Color( 0.14f, 0.13f, 0.24f ); }
				if ( sky.IsValid() ) { sky.SkyMaterial = todSkyMat; sky.Tint = new Color( 0.78f, 0.58f, 0.56f ); }
				if ( amb.IsValid() ) amb.Color = new Color( 0.04f, 0.04f, 0.065f );
				if ( fog.IsValid() ) { fog.StartDistance = 500f; fog.EndDistance = 3000f; fog.Color = new Color( 0.22f, 0.16f, 0.20f, 0.52f ); }
				break;
			case ZTimeOfDay.Night:
				if ( fog.IsValid() ) fog.Enabled = true;
				if ( sun.IsValid() ) { sun.Shadows = true; sun.WorldRotation = new Angles( 38f, -35f, 0f ).ToRotation(); sun.LightColor = new Color( 0.22f, 0.30f, 0.48f ) * 0.50f; sun.SkyColor = new Color( 0.035f, 0.055f, 0.095f ); }
				if ( sky.IsValid() ) { sky.SkyMaterial = todSkyMat; sky.Tint = new Color( 0.08f, 0.10f, 0.16f ); }
				if ( amb.IsValid() ) amb.Color = new Color( 0.020f, 0.026f, 0.042f );
				if ( fog.IsValid() ) { fog.StartDistance = 350f; fog.EndDistance = 2400f; fog.Color = new Color( 0.03f, 0.04f, 0.07f, 0.68f ); }
				break;
			case ZTimeOfDay.DarkFog:
				if ( fog.IsValid() ) fog.Enabled = true;
				if ( sun.IsValid() ) { sun.Shadows = true; sun.WorldRotation = new Angles( 42f, -35f, 0f ).ToRotation(); sun.LightColor = new Color( 0.14f, 0.16f, 0.22f ) * 0.24f; sun.SkyColor = new Color( 0.015f, 0.018f, 0.028f ); }
				if ( sky.IsValid() ) { sky.SkyMaterial = todSkyMat; sky.Tint = new Color( 0.02f, 0.03f, 0.04f ); }
				if ( amb.IsValid() ) amb.Color = new Color( 0.010f, 0.012f, 0.018f );
				if ( fog.IsValid() ) { fog.StartDistance = 100f; fog.EndDistance = 720f; fog.Color = new Color( 0.018f, 0.020f, 0.028f, 0.96f ); }
				break;
		}
	}

	// ---- Chat, Announcements & Tracers ----
	public void BroadcastAnnouncement( string text, ZNotifyTone tone )
	{
		StatusBanner = text;
		BroadcastNotifyRpc( text, (int)tone );
	}

	[Rpc.Broadcast]
	private void BroadcastNotifyRpc( string text, int tone ) => ZNotify.PushSystemChatLocal( text, (ZNotifyTone)tone, silent: false );

	[Rpc.Broadcast]
	public void BroadcastRoundTransitionRpc( bool clearNotify, bool clearIntro )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( clearNotify )
		{
			ZNotify.Clear();
			ZPlayer.LootMenuOpen = false;
			ZPlayer.LootingIsBody = false;
			ZPlayer.LootingTarget = null;
			ZPlayer.LootingItems.Clear();
			ZPlayer.LootingTitle = "";
		}
		if ( clearIntro ) ZPlayer.ClearRoleIntro( stopAudio: true );
	}

	[Rpc.Broadcast]
	public void PlayGlobalSoundRpc( string soundPath ) => ZMath.PlaySound2D( soundPath, 0.5f );

	[Rpc.Broadcast]
	public void PlayGlobalMountedSoundRpc( string canonical, float vol = 0.5f, string fallbackEvent = "" )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( canonical ) ) return;
		if ( ZGModContent.TryPlayMountedSound( canonical, null, vol, 1f ) ) return;
		if ( canonical.StartsWith( "mount://gmod/", StringComparison.OrdinalIgnoreCase ) )
		{
			var rel = canonical.Substring( "mount://gmod/".Length );
			if ( ZGModContent.TryPlayMountedSound( "mount://hl2/" + rel, null, vol, 1f ) ) return;
			if ( ZGModContent.TryPlayMountedSound( "mount://css/" + rel, null, vol, 1f ) ) return;
		}
		else if ( canonical.StartsWith( "mount://hl2/", StringComparison.OrdinalIgnoreCase ) )
		{
			var rel = canonical.Substring( "mount://hl2/".Length );
			if ( ZGModContent.TryPlayMountedSound( "mount://gmod/" + rel, null, vol, 1f ) ) return;
		}
		if ( !string.IsNullOrEmpty( fallbackEvent ) )
			ZMath.PlaySound2D( fallbackEvent, vol );
	}

	[Rpc.Broadcast]
	public void PlayWarningBellRpc( float vol = 0.55f )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( ZGModContent.TryPlayMountedSound( ZGModAssets.SndWarningBell, null, vol, 1f ) ) return;
		if ( ZGModContent.TryPlayMountedSound( "mount://hl2/sound/ambient/alarms/warningbell1.wav.vsnd", null, vol, 1f ) ) return;
		if ( ZGModContent.TryPlayMountedSound( "mount://gmod/sound/ambient/alarms/warningbell1.wav.vsnd", null, vol, 1f ) ) return;
		ZMath.PlaySound2D( ZSounds.RoundEnd, vol );
	}

	public void BroadcastSound3D( string soundOrCanonical, Vector3 pos, float vol = 0.8f, float pitch = 1f, float maxDist = 1800f )
		=> BroadcastSound3DRpc( soundOrCanonical, pos, vol, pitch, maxDist );

	[Rpc.Broadcast]
	public void BroadcastSound3DRpc( string soundOrCanonical, Vector3 pos, float vol, float pitch, float maxDist )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( soundOrCanonical ) ) return;
		if ( soundOrCanonical.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( ZGModContent.TryPlayMountedSound( soundOrCanonical, pos, vol, pitch, maxDist ) ) return;
			if ( soundOrCanonical.StartsWith( "mount://gmod/", StringComparison.OrdinalIgnoreCase ) )
			{
				var rel = soundOrCanonical.Substring( "mount://gmod/".Length );
				if ( ZGModContent.TryPlayMountedSound( "mount://hl2/" + rel, pos, vol, pitch, maxDist ) ) return;
				if ( ZGModContent.TryPlayMountedSound( "mount://css/" + rel, pos, vol, pitch, maxDist ) ) return;
			}
			return;
		}
		ZMath.PlaySound3D( soundOrCanonical, pos, vol, pitch );
	}

	public void NotifyMusicPanic( ZPlayer victim, GameObject attackerGo, float dmg )
	{
		if ( !Networking.IsHost || dmg <= 1f ) return;
		if ( victim.IsValid() && !victim.IsBot )
			victim.AddMusicPanicRpc( Math.Clamp( dmg / 100f * 25f, 0.25f, 4f ) );
		var att = attackerGo?.GetComponentInParent<ZPlayer>();
		if ( att.IsValid() && att != victim && !att.IsBot )
			att.AddMusicPanicRpc( Math.Clamp( dmg / 100f * 5f, 0.1f, 2f ) );
	}

	public void BroadcastLocalPhrase( ZPlayer speaker, string text )
	{
		if ( !Networking.IsHost || !speaker.IsValid() ) return;
		var col = speaker.PlayerData.IsValid() ? speaker.PlayerData.NameColor : Color.White;
		bool berserk = speaker.Organism?.BerserkActive == true;
		bool furry = speaker.PlayerClass == ZPlayerClassId.Furry;
		DeliverChatRpc( speaker.RpName, text, (int)ZChatChannel.Local, col, speaker.GetEyeTransform().Position, 512f, 3000f, 0, (int)speaker.Team, false, berserk, furry );
	}

	[Rpc.Broadcast]
	public void BroadcastVocalRpc( int kind, Vector3 pos ) => ZGModContent.TryPlayVocal( kind, pos );

	public void BroadcastTracer( Vector3 start, Vector3 end, float speed = 25000f, float length = 150f ) => SpawnTracerRpc( start, end, speed, length );

	// Batched tracer broadcast: a whole shot volley (pellets + ricochets + penetrations) travels in one RPC
	// as flat [start0,end0,start1,end1,...] pairs instead of one RPC per segment.
	// shooterSteamId lets the shooter's own client skip the delayed server copy (it already drew a 0ms predicted tracer).
	public void BroadcastTracers( List<Vector3> segments, float speed = 25000f, float length = 150f, ulong shooterSteamId = 0 )
	{
		if ( segments is null || segments.Count < 2 ) return;
		var pts = segments.ToArray();
		// [Rpc.Broadcast] does not execute on the sender (host), so draw locally for a listen host's own view
		if ( Networking.IsHost && !Application.IsDedicatedServer && Scene.IsValid() )
		{
			for ( int i = 0; i + 1 < pts.Length; i += 2 )
				ZBloodSystem.SpawnTracer( Scene, pts[i], pts[i + 1], speed, length );
		}
		BroadcastTracersRpc( pts, speed, length, shooterSteamId );
	}

	[Rpc.Broadcast]
	private void BroadcastTracersRpc( Vector3[] points, float speed, float length, ulong shooterSteamId )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || points is null ) return;
		if ( shooterSteamId != 0 && GetEffectiveLocalSteamId() == shooterSteamId ) return;
		for ( int i = 0; i + 1 < points.Length; i += 2 )
			ZBloodSystem.SpawnTracer( Scene, points[i], points[i + 1], speed, length );
	}

	[Rpc.Broadcast]
	private void SpawnTracerRpc( Vector3 start, Vector3 end, float speed, float length )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		ZBloodSystem.SpawnTracer( Scene, start, end, speed, length );
	}

	public void BroadcastBloodSquirt( Vector3 pos, Vector3 dir, int ticks = 250, bool arterial = true, Guid targetGoId = default, string boneName = null )
		=> SpawnBloodSquirtRpc( pos, dir, ticks, arterial, targetGoId, boneName ?? "" );

	[Rpc.Broadcast]
	private void SpawnBloodSquirtRpc( Vector3 pos, Vector3 dir, int ticks, bool arterial, Guid targetGoId = default, string boneName = "" )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		SkinnedModelRenderer targetSmr = null;
		if ( targetGoId != default && !string.IsNullOrEmpty( boneName ) )
		{
			var targetGo = Scene.Directory.FindByGuid( targetGoId );
			if ( targetGo.IsValid() )
			{
				var ply = targetGo.GetComponent<ZPlayer>() ?? targetGo.GetComponentInParent<ZPlayer>();
				targetSmr = ply.IsValid()
					? ply.ActiveVisualRenderer
					: (targetGo.GetComponent<ZCorpse>()?.Renderer ?? targetGo.GetComponentInChildren<SkinnedModelRenderer>());
			}
		}
		ZBloodSystem.StartBloodSquirt( Scene, pos, dir, ticks, arterial, targetSmr, string.IsNullOrEmpty( boneName ) ? null : boneName );
	}

	public void BroadcastBulletDrop( Vector3 pos, Vector3 normal, Vector3 inDir ) => SpawnBulletDropRpc( pos, normal, inDir );

	[Rpc.Broadcast]
	private void SpawnBulletDropRpc( Vector3 pos, Vector3 normal, Vector3 inDir )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		ZBloodSystem.SpawnBulletDrop( Scene, pos, normal, inDir );
	}

	public void BroadcastPrefabFx( string path, Vector3 pos, Rotation rot, float scale = 1f, float life = 3f, Guid parentId = default )
		=> BroadcastPrefabFxRpc( path, pos, rot, scale, life, parentId );

	[Rpc.Broadcast]
	public void BroadcastPrefabFxRpc( string path, Vector3 pos, Rotation rot, float scale, float life, Guid parentId )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() || string.IsNullOrEmpty( path ) ) return;
		var parent = parentId != default ? Scene.Directory.FindByGuid( parentId ) : null;
		ZBloodSystem.SpawnPrefabFx( Scene, path, pos, rot, life, scale, parent );
	}

	public void BroadcastBloodDecal( Vector3 pos, Vector3 normal, float size = 18f, bool arterial = true, Guid parentId = default )
		=> BroadcastBloodDecalRpc( pos, normal, size, arterial, parentId );

	[Rpc.Broadcast]
	public void BroadcastBloodDecalRpc( Vector3 pos, Vector3 normal, float size, bool arterial, Guid parentId )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var parent = parentId != default ? Scene.Directory.FindByGuid( parentId ) : null;
		Color tint = arterial ? new Color( 1.0f, 0.78f, 0.78f ) : new Color( 0.55f, 0.36f, 0.36f );
		ZBloodSystem.SpawnBloodDecal( Scene, pos, normal, size, tint, parent );
	}

	public void BroadcastBloodImpact( Vector3 pos, Vector3 normal, Vector3 dir, float dmg )
		=> BroadcastBloodImpactRpc( pos, normal, dir, dmg );

	[Rpc.Broadcast]
	public void BroadcastBloodImpactRpc( Vector3 pos, Vector3 normal, Vector3 dir, float dmg )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		ZBloodSystem.SpawnBloodImpactSpray( Scene, pos, normal, dir, dmg );
	}

	public void BroadcastGoreBurst( Vector3 pos, Vector3 force, int count = 1, int meatChunks = 0 )
		=> BroadcastGoreBurstRpc( pos, force, count, meatChunks );

	[Rpc.Broadcast]
	public void BroadcastGoreBurstRpc( Vector3 pos, Vector3 force, int count, int meatChunks )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		int n = Math.Clamp( count, 1, 6 );
		for ( int i = 0; i < n; i++ )
			ZBloodSystem.SpawnGoreBurst( Scene, pos, force );
		if ( meatChunks > 0 )
			ZBloodSystem.SpawnMeatGore( Scene, pos, Math.Clamp( meatChunks, 1, 14 ), force );
	}

	public void BroadcastScreenShake( Vector3 pos, float amp, float freq, float dur, float radius ) => SpawnScreenShakeRpc( pos, amp, freq, dur, radius );

	[Rpc.Broadcast]
	private void SpawnScreenShakeRpc( Vector3 pos, float amp, float freq, float dur, float radius )
	{
		if ( Application.IsDedicatedServer ) return;
		ZPlayer.Local?.AddScreenShake( pos, amp, freq, dur, radius );
	}
	[Rpc.Broadcast]
	private void DeliverChatRpc( string sender, string text, int chInt, Color color, Vector3 origin, float clearDist, float maxDist, int radioTenths, int senderTeam, bool isWhisper, bool isBerserk, bool isFurry )
	{
		var ch = (ZChatChannel)chInt;
		var localPd = ZPlayerData.Local;
		var localPly = ZPlayer.Local;
		bool localAlive = localPly.IsValid() && localPly.Organism.IsValid() && localPly.Organism.Alive;

		if ( ch == ZChatChannel.Dead && localAlive ) return;
		// CRITICAL: Unconscious living players cannot hear Local, Radio, or Traitor chat (sv_comunication.lua:25)
		if ( localAlive && localPly.Organism.Otrub && ch is ZChatChannel.Local or ZChatChannel.Radio or ZChatChannel.Traitor ) return;
		if ( ch == ZChatChannel.Traitor && localPd?.Role != ZRole.Traitor ) return;

		if ( ch == ZChatChannel.Radio && localPd.IsValid() && localPd.RadioEnabled && localPd.RadioChannelTenths == radioTenths && localPly.IsValid() && localPly.Inventory?.HasWeapon( "weapon_walkie_talkie" ) == true )
		{
			if ( !Application.IsDedicatedServer )
			{
				int beepIdx = Game.Random.Int( 1, 8 );
				var beepPath = $"mount://gmod/sound/radio/voip_end_transmit_beep_0{beepIdx}.wav.vsnd";
				if ( !ZGModContent.TryPlayMountedSound( beepPath, null, 0.35f, Game.Random.Float( 0.94f, 1.04f ) ) )
					ZMath.PlaySound2D( ZSounds.RadioBeep, 0.30f );
			}
			ZNotify.PushChatLocal( $"[RADIO {radioTenths / 10f:F1}] {sender}", text, ch, new Color( 0.45f, 0.92f, 0.55f ), isWhisper: false, isBerserk: isBerserk, isFurry: isFurry );
			return;
		}

		if ( (ch == ZChatChannel.Local || ch == ZChatChannel.Radio) && localAlive )
		{
			float dist = localPly.GetEyeTransform().Position.Distance( origin );
			float effMax = maxDist > 0f ? maxDist : (isWhisper ? 100f : 3000f);
			if ( dist > effMax ) return;
			if ( clearDist > 0f && dist > clearDist )
			{
				float frac = Math.Clamp( (dist - clearDist) / clearDist, 0f, 1.0f );
				var arr = text.ToCharArray();
				for ( int i = 0; i < arr.Length; i++ )
					if ( arr[i] != ' ' && Game.Random.Float() < frac ) arr[i] = '-';
				text = new string( arr );
			}
		}

		ZNotify.PushChatLocal( sender, text, ch, color, isWhisper: isWhisper, isBerserk: isBerserk, isFurry: isFurry );
	}
	[Rpc.Broadcast]
	private void ReopenRtvMenuRpc( Guid callerId )
	{
		if ( Application.IsDedicatedServer || Connection.Local?.Id != callerId ) return;
		RtvReopenNonce++;
		ZHud.ReopenRtvMenu();
	}

	// ---- Host RPC Stubs (implementations live in ZGameManager.Host.cs / ZGameManager.Modes.Host.cs) ----
	[Rpc.Host]
	public void RequestAddCustomSpawnRpc( int kindInt, Vector3 pos, float yaw )
	{
		Server_RequestAddCustomSpawn( kindInt, pos, yaw );
	}

	[Rpc.Host]
	public void RequestRemoveNearestCustomSpawnRpc( Vector3 refPos, int filterKind = -1 )
	{
		Server_RequestRemoveNearestCustomSpawn( refPos, filterKind );
	}

	[Rpc.Host]
	public void RequestUndoLastCustomSpawnRpc()
	{
		Server_RequestUndoLastCustomSpawn();
	}

	[Rpc.Host]
	public void RequestClearCustomSpawnsRpc( int filterKind = -1 )
	{
		Server_RequestClearCustomSpawns( filterKind );
	}

	[Rpc.Host]
	public void RequestSetAdminRpc( ulong targetSteamId, bool grant )
	{
		Server_RequestSetAdmin( targetSteamId, grant );
	}

	[Rpc.Host]
	public void RequestSetOwnerRpc( ulong targetSteamId, bool grant )
	{
		Server_RequestSetOwner( targetSteamId, grant );
	}

	[Rpc.Host]
	public void RequestSetDebugBallisticsWatchRpc( bool enabled )
	{
		Server_RequestSetDebugBallisticsWatch( enabled );
	}

	[Rpc.Host]
	public void RequestForgiveTeamkillRpc()
	{
		Server_RequestForgiveTeamkill();
	}

	[Rpc.Host]
	public void SendChatMessageRpc( string rawText, bool whisper )
	{
		Server_SendChatMessage( rawText, whisper );
	}

	[Rpc.Host]
	public void RequestSetModeRpc( int modeInt, int subInt, bool immediate )
	{
		Server_RequestSetMode( modeInt, subInt, immediate );
	}

	[Rpc.Host]
	public void RequestSetDefenseSubModeRpc( int subInt )
	{
		Server_RequestSetDefenseSubMode( subInt );
	}

	[Rpc.Host]
	public void RequestRestartRoundRpc()
	{
		Server_RequestRestartRound();
	}

	[Rpc.Host]
	public void RequestAddBotsRpc( int count )
	{
		Server_RequestAddBots( count );
	}

	[Rpc.Host]
	public void RequestKickBotsRpc()
	{
		Server_RequestKickBots();
	}

	[Rpc.Host]
	public void RequestSetTimeOfDayRpc( int tod )
	{
		Server_RequestSetTimeOfDay( tod );
	}

	[Rpc.Host]
	public void RequestSetAmbientTempRpc( float temp )
	{
		Server_RequestSetAmbientTemp( temp );
	}

	[Rpc.Host]
	public void RequestToggleConVarRpc( string key )
	{
		Server_RequestToggleConVar( key );
	}

	[Rpc.Host]
	public void RequestLoadMapRpc( string mapName )
	{
		Server_RequestLoadMap( mapName );
	}

	[Rpc.Host]
	public void RequestStartRtvRpc()
	{
		Server_RequestStartRtv();
	}

	[Rpc.Host]
	public void RequestVoteRtvRpc( string mapName )
	{
		Server_RequestVoteRtv( mapName );
	}

	[Rpc.Host]
	public void RequestAdminHurtSelfRpc( int kind )
	{
		Server_RequestAdminHurtSelf( kind );
	}

	[Rpc.Host]
	public void RequestRespawnRpc()
	{
		Server_RequestRespawn();
	}

	[Rpc.Host]
	public void RequestToggleSpectatorRpc()
	{
		Server_RequestToggleSpectator();
	}

	[Rpc.Host]
	public void RequestUpdateAppearanceRpc( string rpName, string outfitId )
	{
		Server_RequestUpdateAppearance( rpName, outfitId );
	}

	[Rpc.Host]
	public void RequestBuyShopItemRpc( string entryId, bool preferTraitor = false )
	{
		Server_RequestBuyShopItem( entryId, preferTraitor );
	}

	[Rpc.Host]
	public void RequestBuyAttachmentRpc( string weaponId, string attId )
	{
		Server_RequestBuyAttachment( weaponId, attId );
	}

	[Rpc.Host]
	public void RequestAdminGiveRpc( string weaponId )
	{
		Server_RequestAdminGive( weaponId );
	}

	[Rpc.Host]
	public void RequestAdminArmorRpc( string armorId )
	{
		Server_RequestAdminArmor( armorId );
	}

	[Rpc.Host]
	public void RequestAdminAmmoRpc( string ammoType = "", int amount = 120 )
	{
		Server_RequestAdminAmmo( ammoType, amount );
	}

	[Rpc.Host]
	public void RequestAdminHealRpc()
	{
		Server_RequestAdminHeal();
	}

	[Rpc.Host]
	public void RequestAdminGodRpc()
	{
		Server_RequestAdminGod();
	}

	[Rpc.Host]
	public void RequestAdminSetRoleRpc( int roleInt )
	{
		Server_RequestAdminSetRole( roleInt );
	}

	[Rpc.Host]
	public void RequestCommanderSupplyRpc( int kind )
	{
		Server_RequestCommanderSupply( kind );
	}

	[Rpc.Host]
	public void RequestPossessAllyBotRpc( Vector3 specPos )
	{
		Server_RequestPossessAllyBot( specPos );
	}

	[Rpc.Host]
	public void RequestRespawnLootPropsRpc()
	{
		Server_RequestRespawnLootProps();
	}
}
