namespace ZCity;

public sealed record ZWorkshopMapInfo(
	string Ident,
	string Title,
	string Thumb,
	string Category,
	ulong WorkshopId = 0 );

/// <summary>
/// Manages Z-City's Steam Workshop map catalog, native scene adoption (via Game.ChangeSceneAsync + SystemScene),
/// water surface &amp; WaterVolume setup, Vulkan GTX 1660 SUPER lighting/probe safety, and door/barrel wiring.
/// </summary>
public sealed partial class ZMapLoader : Component
{
	public const string DefaultCubemapPath = "textures/cubemaps/default2.vtex";
	public const string DefaultMapId = "facepunch.construct";
	public const ulong DefaultMapWorkshopId = 3819060209UL;
	public const string DefaultMapTitle = "Construct";
	public const string DefaultClueMapId = "3831075786";
	public const string DefaultClueMapTitle = "Clue";
	public const string DefaultClueMapThumb = "https://images.steamusercontent.com/ugc/13426768877415453274/4B37DDD239B47A704B9BCEE8F61516D62F4AAA7B/";
	public const string BootstrapMarkerName = "__ZCityBootstrapScene";

	public static string CurrentMapName { get; set; } = DefaultMapId;
	public static ulong CurrentMapWorkshopId { get; set; } = DefaultMapWorkshopId;
	public static bool IsLoadingMap { get; set; }
	public static string LoadingMapTarget { get; set; } = "";
	public static string LoadingStatusText { get; set; } = "";
	public static string LastMapLoadError { get; set; } = "";
	public static int MapLoadRevision { get; set; }
	public static int WorkshopCatalogVersion { get; private set; }
	public static bool IsSearchingWorkshopMaps { get; private set; }

	private static readonly string[] FireBarrelModelHints =
	[
		"oildrum001_explosive",
		"gascan001a",
		"metalgascan",
		"canister_propane01a"
	];

	private static readonly string[] ShrapnelCanisterModelHints =
	[
		"propane_tank001a",
		"propanecanister001a",
		"canister01a",
		"canister02a"
	];

	// Construct (facepunch.construct / 3819060209) is ALWAYS #1 FIRST in the map list and default startup map
	private static readonly ZWorkshopMapInfo DefaultMapInfo = new( DefaultMapId, DefaultMapTitle, "", "Sandbox", DefaultMapWorkshopId );
	private static readonly ZWorkshopMapInfo DefaultClueInfo = new( DefaultClueMapId, DefaultClueMapTitle, DefaultClueMapThumb, "TTT", 3831075786UL );

	private static readonly ZWorkshopMapInfo[] CuratedWorkshopMaps =
	[
		DefaultMapInfo,
		DefaultClueInfo,
		new( "facepunch.flatgrass", "Flatgrass", "", "Sandbox", 3819030036UL ),
		new( "thieves.rpdowntown3t", "RP Downtown", "", "RP" ),
		new( "softsplit.gm_bigcity", "gm_bigcity", "", "City", 3819578493UL ),
		new( "thieves.ttt_rooftops", "TTT Rooftops", "", "TTT", 3819548024UL ),
		new( "smallboxstudio.rpunioncity", "RP Union City", "", "RP" ),
		new( "thieves.innocent_hotel", "Innocent Hotel", "", "TTT", 3819069313UL ),
		new( "thieves.aesthetic", "Aesthetic", "", "City" ),
		new( "thieves.large_backrooms", "Large Backrooms", "", "Horror" ),
		new( "facepunch.flatgrass_classic", "Flatgrass Classic", "", "Sandbox", 3819056587UL ),
	];

	private static readonly List<ZWorkshopMapInfo> _workshopMaps = new( CuratedWorkshopMaps );
	private static readonly Dictionary<string, ZWorkshopMapInfo> _workshopByIdent = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<string, ulong> _identToWorkshopId = new( StringComparer.OrdinalIgnoreCase );
	private static readonly Dictionary<ulong, string> _workshopIdToIdent = new();
	private static readonly Dictionary<ulong, string> _workshopIdToTitle = new();
	private static bool _initialWorkshopFetchStarted;
	private static string _lastWorkshopQuery = "";
	private bool _clientScenePrepared;

	static ZMapLoader()
	{
		foreach ( var m in CuratedWorkshopMaps )
		{
			_workshopByIdent[m.Ident] = m;
			if ( m.WorkshopId > 0 )
				RegisterMapAlias( m.Ident, m.WorkshopId, m.Title, m.Thumb );
		}
	}

	public static IReadOnlyList<ZWorkshopMapInfo> WorkshopMaps => _workshopMaps;

	public static void RegisterMapAlias( string ident, ulong workshopId, string title = null, string thumb = null )
	{
		if ( workshopId > 0 )
		{
			if ( !string.IsNullOrWhiteSpace( ident ) && !TryParseWorkshopSceneId( ident, out _ ) )
			{
				var normIdent = ident.Trim();
				_identToWorkshopId[normIdent] = workshopId;
				_workshopIdToIdent[workshopId] = normIdent;
			}
			if ( !string.IsNullOrWhiteSpace( title ) )
				_workshopIdToTitle[workshopId] = title.Trim();
		}

		if ( !string.IsNullOrWhiteSpace( ident ) )
		{
			var key = ident.Trim();
			if ( _workshopByIdent.TryGetValue( key, out var existing ) )
			{
				_workshopByIdent[key] = existing with
				{
					Title = !string.IsNullOrWhiteSpace( title ) ? title.Trim() : existing.Title,
					Thumb = !string.IsNullOrWhiteSpace( thumb ) ? thumb : existing.Thumb,
					WorkshopId = workshopId > 0 ? workshopId : existing.WorkshopId
				};
			}
			else if ( !string.IsNullOrWhiteSpace( title ) || workshopId > 0 )
			{
				var resolvedTitle = !string.IsNullOrWhiteSpace( title ) ? title.Trim() : key;
				_workshopByIdent[key] = new ZWorkshopMapInfo( key, resolvedTitle, thumb ?? "", ClassifyWorkshopMap( key, resolvedTitle ), workshopId );
			}
		}

		if ( workshopId > 0 )
		{
			string widStr = workshopId.ToString();
			if ( !_workshopByIdent.ContainsKey( widStr ) && !string.IsNullOrWhiteSpace( title ) )
			{
				var t = title.Trim();
				_workshopByIdent[widStr] = new ZWorkshopMapInfo( widStr, t, thumb ?? "", ClassifyWorkshopMap( ident ?? widStr, t ), workshopId );
			}
		}
	}

	public static ulong ResolveKnownWorkshopId( string mapName )
	{
		if ( string.IsNullOrWhiteSpace( mapName ) ) return 0;
		if ( TryParseWorkshopSceneId( mapName, out ulong wid ) ) return wid;
		var norm = NormalizeMapName( mapName );
		if ( TryParseWorkshopSceneId( norm, out wid ) ) return wid;
		if ( _identToWorkshopId.TryGetValue( norm, out wid ) && wid > 0 ) return wid;
		if ( _workshopByIdent.TryGetValue( norm, out var info ) && info.WorkshopId > 0 ) return info.WorkshopId;
		return 0;
	}

	public static string ResolveAlternateMapKey( string mapName )
	{
		if ( string.IsNullOrWhiteSpace( mapName ) ) return null;
		var norm = NormalizeMapName( mapName );
		if ( TryParseWorkshopSceneId( norm, out ulong wid ) )
		{
			if ( _workshopIdToIdent.TryGetValue( wid, out var ident ) )
				return ident;
			return null;
		}
		if ( _identToWorkshopId.TryGetValue( norm, out ulong mapped ) && mapped > 0 )
			return mapped.ToString();
		return null;
	}

	public static bool IsSameMap( string a, string b )
	{
		if ( string.IsNullOrWhiteSpace( a ) || string.IsNullOrWhiteSpace( b ) ) return false;
		var na = NormalizeMapName( a );
		var nb = NormalizeMapName( b );
		if ( string.Equals( na, nb, StringComparison.OrdinalIgnoreCase ) ) return true;
		ulong wa = ResolveKnownWorkshopId( na );
		ulong wb = ResolveKnownWorkshopId( nb );
		return wa > 0 && wa == wb;
	}

	/// <summary>
	/// Parses numeric Steam Workshop IDs ("3831075786", "workshop://3831075786", or Steam Workshop URLs).
	/// </summary>
	public static bool TryParseWorkshopSceneId( string raw, out ulong workshopId )
	{
		workshopId = 0;
		if ( string.IsNullOrWhiteSpace( raw ) ) return false;
		var s = raw.Trim();
		if ( s.StartsWith( "workshop://", StringComparison.OrdinalIgnoreCase ) )
			s = s["workshop://".Length..].Trim();
		else if ( s.Contains( "steamcommunity.com", StringComparison.OrdinalIgnoreCase ) )
		{
			int idx = s.IndexOf( "id=", StringComparison.OrdinalIgnoreCase );
			if ( idx >= 0 )
			{
				s = s[(idx + 3)..];
				int amp = s.IndexOfAny( [ '&', '#', '/', ' ' ] );
				if ( amp >= 0 ) s = s[..amp];
			}
		}
		return s.Length >= 6 && ulong.TryParse( s, out workshopId ) && workshopId > 0;
	}

	public static bool IsMapAssetPath( string raw )
	{
		if ( string.IsNullOrWhiteSpace( raw ) ) return false;
		var s = raw.Trim();
		if ( s.Contains( "map_startup.scene", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "zcity_block.scene", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "system.scene", StringComparison.OrdinalIgnoreCase ) )
			return false;
		return s.EndsWith( ".scene", StringComparison.OrdinalIgnoreCase )
			|| s.EndsWith( ".vpk", StringComparison.OrdinalIgnoreCase )
			|| s.EndsWith( ".vmap", StringComparison.OrdinalIgnoreCase );
	}

	public static string NormalizeMapNamePublic( string raw ) => NormalizeMapName( raw );

	public static bool IsBootstrapScene( Scene scene )
	{
		if ( !scene.IsValid() ) return false;
		foreach ( var c in scene.Children )
		{
			if ( c.IsValid() && string.Equals( c.Name, BootstrapMarkerName, StringComparison.OrdinalIgnoreCase ) )
				return true;
		}
		return false;
	}

	public static string ResolveNativeSceneMapName( Scene scene )
	{
		var netMap = Networking.MapName;
		if ( !string.IsNullOrWhiteSpace( netMap ) && !netMap.Contains( "map_startup", StringComparison.OrdinalIgnoreCase ) )
			return NormalizeMapName( netMap );

		var launch = LaunchArguments.Map;
		if ( !string.IsNullOrWhiteSpace( launch ) && !launch.Contains( "map_startup", StringComparison.OrdinalIgnoreCase ) )
			return NormalizeMapName( launch );

		if ( scene.IsValid() )
		{
			var mi = scene.GetAllComponents<MapInstance>().FirstOrDefault( m => m.IsValid() && !string.IsNullOrWhiteSpace( m.MapName ) );
			if ( mi.IsValid() )
				return NormalizeMapName( mi.MapName );

			if ( !string.IsNullOrWhiteSpace( scene.Name )
				&& !string.Equals( scene.Name, "Scene", StringComparison.OrdinalIgnoreCase )
				&& !scene.Name.Contains( "Bootstrap", StringComparison.OrdinalIgnoreCase ) )
				return NormalizeMapName( scene.Name );
		}

		return DefaultMapId;
	}

	private static bool IsSystemOrRuntimeRoot( GameObject go )
	{
		if ( !go.IsValid() ) return true;
		if ( string.Equals( go.Name, "Core", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( string.Equals( go.Name, BootstrapMarkerName, StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( string.Equals( go.Name, "AutoSpawnPoints", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( string.Equals( go.Name, "CustomSpawnPoints", StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( go.Tags.Has( "player" ) || go.Tags.Has( "ragdoll" ) || go.Tags.Has( "corpse" ) || go.Tags.Has( "pickup" ) || go.Tags.Has( "weapon" ) || go.Tags.Has( "effect" ) )
			return true;
		if ( go.GetComponentInChildren<ZGameManager>( true ).IsValid()
			|| go.GetComponentInChildren<ZMapLoader>( true ).IsValid()
			|| go.GetComponentInChildren<ZPlayer>( true ).IsValid()
			|| go.GetComponentInChildren<ZPlayerData>( true ).IsValid() )
			return true;
		return false;
	}

	/// <summary>
	/// Ensures native WaterBody surfaces stay intact and legacy Hammer/VPK "water"-tagged triggers get
	/// native Sandbox.WaterVolume buoyancy + "water" surface material (mirroring Facepunch Sandbox).
	/// </summary>
	public static void EnsureSceneWaterVolumes( Scene scene )
	{
		if ( !scene.IsValid() ) return;

		int waterBodies = 0;
		foreach ( var wb in scene.GetAllComponents<WaterBody>() )
		{
			if ( wb.IsValid() && wb.Active )
				waterBodies++;
		}

		int wiredLegacy = 0;
		var waterSurface = Surface.FindByName( "water" );
		foreach ( var col in scene.GetAllComponents<Collider>() )
		{
			if ( !col.IsValid() || !col.Active ) continue;
			if ( !col.Tags.Has( "water" ) ) continue;

			if ( waterSurface is not null && col.Surface is null )
				col.Surface = waterSurface;

			// Never double-attach legacy WaterVolume on triggers already owned by a modern WaterBody
			if ( col.GetComponent<WaterBody>() is not null || col.GetComponentInParent<WaterBody>() is not null ) continue;

			if ( col.IsTrigger && col.GetComponent<WaterVolume>() is null )
			{
				var wv = col.GameObject.AddComponent<WaterVolume>();
				var bounds = col.GetWorldBounds();
				float topOffset = bounds.Maxs.z - col.WorldPosition.z;
				if ( float.IsFinite( topOffset ) && topOffset > 0.5f && topOffset < 8192f )
					wv.SurfaceOffset = topOffset;
				wiredLegacy++;
			}
		}

		if ( waterBodies > 0 || wiredLegacy > 0 )
			Log.Info( $"[Z-City] Water ready: WaterBody={waterBodies}, LegacyWaterVolume={wiredLegacy}" );
	}

	/// <summary>
	/// Prepares a scene that was loaded natively via Game.ChangeSceneAsync / ESC -> Change Map / +map
	/// with scenes/system.scene additively attached. Waits for any MapInstance VPK to finish loading,
	/// sets Core/Main Camera safely (preserving RenderTexture/reflection cameras), wires water &amp; doors,
	/// enforces Vulkan GTX 1660 SUPER light/probe invariants, and generates NavMesh/spawns on host.
	/// </summary>
	public async Task<bool> PrepareLoadedSceneMapAsync( string mapName, bool isServerBoot = false )
	{
		if ( !Scene.IsValid() ) return false;
		if ( !isServerBoot && _clientScenePrepared ) return true;

		mapName = NormalizeMapName( mapName );
		LoadingMapTarget = mapName;
		LoadingStatusText = $"Подготовка {ResolveWorkshopTitle( mapName )}...";

		try
		{
			// Wait for any engine-created MapInstance (VPK maps) to finish loading before probing geometry or water
			float mapWaitDeadline = Time.Now + 60f;
			while ( Scene.IsValid() && Time.Now < mapWaitDeadline )
			{
				bool anyLoading = false;
				foreach ( var mi in Scene.GetAllComponents<MapInstance>() )
				{
					if ( !mi.IsValid() ) continue;
					if ( !mi.IsLoaded || mi.GameObject.Flags.Contains( GameObjectFlags.Loading ) )
					{
						anyLoading = true;
						break;
					}
				}
				if ( !anyLoading ) break;
				await Task.Frame();
			}

			await Task.Frame();
			await Task.Frame();
			if ( !Scene.IsValid() ) return false;

			// Pick our Core/Main Camera as authoritative main camera
			CameraComponent coreCam = null;
			foreach ( var c in Scene.Children )
			{
				if ( c.IsValid() && string.Equals( c.Name, "Core", StringComparison.OrdinalIgnoreCase ) )
				{
					coreCam = c.GetComponentInChildren<CameraComponent>( true );
					break;
				}
			}
			coreCam ??= Scene.Camera;

			var nativeRoots = new List<GameObject>();
			foreach ( var root in Scene.Children )
			{
				if ( !root.IsValid() || IsSystemOrRuntimeRoot( root ) ) continue;
				root.Tags.Add( "zcity_map" );
				nativeRoots.Add( root );

				// Strip only competing scene main cameras (preserve RenderTexture cameras such as water/mirror/CCTV!)
				foreach ( var cam in root.GetComponentsInChildren<CameraComponent>( true ).ToArray() )
				{
					if ( cam.IsValid() && cam != coreCam && cam.RenderTexture is null )
						cam.Destroy();
				}
				foreach ( var listener in root.GetComponentsInChildren<AudioListener>( true ).ToArray() )
					listener.Destroy();
				foreach ( var pl in root.GetComponentsInChildren<PointLight>( true ) )
					pl.Shadows = false;
				foreach ( var sl in root.GetComponentsInChildren<SpotLight>( true ) )
					sl.Shadows = false;
			}
			if ( coreCam.IsValid() ) coreCam.IsMainCamera = true;

			WireMountedBspInteractables( nativeRoots );
			EnsureSceneWaterVolumes( Scene );

			bool isNightMap = IsNightMapName( mapName );
			bool hasDir = nativeRoots.Any( r => r.IsValid() && r.GetComponentsInChildren<DirectionalLight>( true ).Any( d => d.IsValid() && d.Active ) );
			bool hasAmb = nativeRoots.Any( r => r.IsValid() && r.GetComponentsInChildren<AmbientLight>( true ).Any( a => a.IsValid() && a.Active ) );
			bool hasSky = nativeRoots.Any( r => r.IsValid() && r.GetComponentsInChildren<SkyBox2D>( true ).Any( s => s.IsValid() && s.Active ) );
			bool hasEnv = nativeRoots.Any( r => r.IsValid() && r.GetComponentsInChildren<EnvmapProbe>( true ).Any( e => e.IsValid() && e.Active ) );
#pragma warning disable CS0618
			bool hasFog = nativeRoots.Any( r => r.IsValid() && r.GetComponentsInChildren<GradientFog>( true ).Any() );
#pragma warning restore CS0618

			if ( !hasAmb )
			{
				var ambGo = new GameObject( true, "ZMapAmbient" ) { NetworkMode = NetworkMode.Never };
				ambGo.Tags.Add( "zcity_map" );
				var amb = ambGo.AddComponent<AmbientLight>();
				amb.Color = isNightMap ? new Color( 0.03f, 0.04f, 0.06f ) : new Color( 0.07f, 0.08f, 0.11f );
			}
			if ( !hasDir )
			{
				var sunGo = new GameObject( true, "ZMapSun" ) { NetworkMode = NetworkMode.Never };
				sunGo.Tags.Add( "zcity_map" );
				sunGo.WorldRotation = new Angles( isNightMap ? 38f : 52f, -45f, 0f ).ToRotation();
				var sun = sunGo.AddComponent<DirectionalLight>();
				sun.LightColor = isNightMap ? new Color( 0.24f, 0.32f, 0.48f ) * 0.45f : new Color( 2.6f, 2.5f, 2.35f );
				sun.SkyColor = isNightMap ? new Color( 0.04f, 0.06f, 0.10f ) : new Color( 0.26f, 0.31f, 0.38f );
				sun.Shadows = true;
			}
			if ( !hasSky )
			{
				var skyGo = new GameObject( true, "ZMapSky" ) { NetworkMode = NetworkMode.Never };
				skyGo.Tags.Add( "zcity_map" );
				var sky = skyGo.AddComponent<SkyBox2D>();
				sky.SkyMaterial = Material.Load( isNightMap ? ZModels.SkyDark : ZModels.SkyOvercast );
				sky.SkyIndirectLighting = true;
				sky.Tint = isNightMap ? new Color( 0.16f, 0.20f, 0.28f ) : Color.White;
			}
			if ( !hasFog )
			{
				var fogGo = new GameObject( true, "ZMapFog" ) { NetworkMode = NetworkMode.Never };
				fogGo.Tags.Add( "zcity_map" );
#pragma warning disable CS0618
				var fog = fogGo.AddComponent<GradientFog>();
				fog.Enabled = false;
				fog.StartDistance = 650f;
				fog.EndDistance = 3800f;
				fog.Height = 100f;
				fog.FalloffExponent = 1f;
				fog.VerticalFalloffExponent = 1f;
				fog.Color = new Color( 0.42f, 0.46f, 0.50f, 0.48f );
#pragma warning restore CS0618
			}

			SanitizeSceneEnvmapProbes( isNightMap );

			BBox? mapInstBounds = null;
			foreach ( var mi in Scene.GetAllComponents<MapInstance>() )
			{
				if ( mi.IsValid() && mi.IsLoaded && mi.Bounds.Size.LengthSquared > 64f )
				{
					mapInstBounds = mi.Bounds;
					break;
				}
			}
			var combinedBounds = ComputeAddedBounds( nativeRoots, mapInstBounds );

			if ( !Application.IsDedicatedServer && !hasEnv )
			{
				var probePos = EstimateMapCenter( nativeRoots, combinedBounds ) + Vector3.Up * 180f;
				var envGo = new GameObject( true, "ZMapEnvmap" ) { NetworkMode = NetworkMode.Never };
				envGo.Tags.Add( "zcity_map" );
				envGo.WorldPosition = probePos;
				var env = envGo.AddComponent<EnvmapProbe>();
				env.Bounds = BBox.FromPositionAndSize( Vector3.Zero, new Vector3( 32768f, 32768f, 16384f ) );
				env.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
				env.Texture = GetSafeCubemapTexture( isNightMap );
				env.TintColor = GetEnvmapTintForTod( ZTimeOfDay.OvercastDay, isNightMap );
				env.Priority = -10;
				env.RenderExcludeTags.Add( "player" );
				env.RenderExcludeTags.Add( "localweapon" );
				env.RenderExcludeTags.Add( "localplayerbody" );
			}

			int validSpawns = 0;
			if ( Networking.IsHost && isServerBoot )
			{
				await RegenerateNavMeshAsync();
				if ( !Scene.IsValid() ) return false;
				validSpawns = EnsureSpawnPoints( combinedBounds );
			}

			CurrentMapName = mapName;
			ulong resolvedWid = ResolveKnownWorkshopId( mapName );
			if ( resolvedWid > 0 ) CurrentMapWorkshopId = resolvedWid;
			MapLoadRevision++;
			if ( !isServerBoot ) _clientScenePrepared = true;

			ZGameManager.Current?.RefreshTimeOfDayVisuals( resetMapSnapshot: true );
			Log.Info( $"[Z-City] Prepared native s&box map: {mapName} (roots={nativeRoots.Count}, spawns={validSpawns}, night={isNightMap}, serverBoot={isServerBoot})" );
			return true;
		}
		catch ( Exception ex )
		{
			LastMapLoadError = ex.Message;
			Log.Warning( $"[Z-City] PrepareLoadedSceneMapAsync({mapName}) failed: {ex.Message}" );
			return false;
		}
		finally
		{
			LoadingMapTarget = "";
			LoadingStatusText = "";
		}
	}

	public static bool IsWorkshopMapIdent( string mapName )
	{
		if ( string.IsNullOrWhiteSpace( mapName ) ) return false;
		var s = mapName.Trim();
		if ( string.Equals( s, "zcity_block", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( TryParseWorkshopSceneId( s, out _ ) ) return true;
		if ( IsMapAssetPath( s ) ) return true;
		int dot = s.IndexOf( '.' );
		if ( dot <= 0 || dot >= s.Length - 1 ) return false;
		if ( s.EndsWith( ".bsp", StringComparison.OrdinalIgnoreCase ) ) return false;
		return !s.Contains( '/' ) && !s.Contains( '\\' ) && !s.Contains( ' ' );
	}

	public static void EnsureWorkshopMapsLoaded()
	{
		if ( _initialWorkshopFetchStarted ) return;
		_initialWorkshopFetchStarted = true;
		_ = RefreshWorkshopMapsAsync( "" );
	}

	public static async Task RefreshWorkshopMapsAsync( string searchQuery = "" )
	{
		string trimmed = (searchQuery ?? "").Trim();
		if ( IsSearchingWorkshopMaps && string.Equals( trimmed, _lastWorkshopQuery, StringComparison.OrdinalIgnoreCase ) )
			return;
		_lastWorkshopQuery = trimmed;
		IsSearchingWorkshopMaps = true;
		WorkshopCatalogVersion++;
		try
		{
			string q = string.IsNullOrEmpty( trimmed )
				? "type:map sort:popular"
				: $"type:map {trimmed}";
			var res = await Package.FindAsync( q, 48, 0 );
			var list = new List<ZWorkshopMapInfo>();
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

			// Construct (facepunch.construct) is ALWAYS #1 FIRST whenever browsing or searching for Construct
			bool includeDefaultFirst = string.IsNullOrEmpty( trimmed )
				|| DefaultMapTitle.Contains( trimmed, StringComparison.OrdinalIgnoreCase )
				|| DefaultMapId.Contains( trimmed, StringComparison.OrdinalIgnoreCase )
				|| DefaultMapWorkshopId.ToString().Contains( trimmed, StringComparison.OrdinalIgnoreCase );
			if ( includeDefaultFirst && seen.Add( DefaultMapInfo.Ident ) )
			{
				var defEntry = _workshopByIdent.TryGetValue( DefaultMapInfo.Ident, out var richDef ) ? richDef : DefaultMapInfo;
				list.Add( defEntry );
			}

			if ( res?.Packages is not null )
			{
				foreach ( var pkg in res.Packages )
				{
					if ( pkg is null || string.IsNullOrWhiteSpace( pkg.FullIdent ) ) continue;
					string ident = pkg.FullIdent.Trim();
					if ( !IsWorkshopMapIdent( ident ) ) continue;
					string title = string.IsNullOrWhiteSpace( pkg.Title ) ? ident : pkg.Title.Trim();
					string thumb = pkg.Thumb ?? "";
					ulong wid = pkg.WorkshopId;
					string cat = ClassifyWorkshopMap( ident, title );
					RegisterMapAlias( ident, wid, title, thumb );
					if ( !seen.Add( ident ) )
					{
						// Refresh enriched thumb/title on already-added default entry
						int idx = list.FindIndex( x => string.Equals( x.Ident, ident, StringComparison.OrdinalIgnoreCase ) );
						if ( idx >= 0 )
							list[idx] = new ZWorkshopMapInfo( ident, title, thumb, cat, wid > 0 ? wid : list[idx].WorkshopId );
						continue;
					}
					var info = new ZWorkshopMapInfo( ident, title, thumb, cat, wid );
					list.Add( info );
				}
			}

			if ( string.IsNullOrEmpty( trimmed ) )
			{
				foreach ( var cm in CuratedWorkshopMaps )
				{
					if ( seen.Add( cm.Ident ) )
						list.Add( _workshopByIdent.TryGetValue( cm.Ident, out var rich ) ? rich : cm );
				}
			}

			_workshopMaps.Clear();
			_workshopMaps.AddRange( list );
		}
		catch ( Exception ex )
		{
			Log.Warning( $"[Z-City] Workshop map search failed: {ex.Message}" );
		}
		finally
		{
			IsSearchingWorkshopMaps = false;
			WorkshopCatalogVersion++;
		}
	}

	private static string ClassifyWorkshopMap( string ident, string title )
	{
		string s = (ident + " " + title).ToLowerInvariant();
		if ( s.Contains( "ttt" ) || s.Contains( "murder" ) || s.Contains( "homicide" ) || s.Contains( "innocent" ) || s.Contains( "clue" ) )
			return "TTT";
		if ( s.Contains( "rp_" ) || s.Contains( "rp " ) || s.Contains( "downtown" ) || s.Contains( "unioncity" ) || s.Contains( "roleplay" ) )
			return "RP";
		if ( s.Contains( "backrooms" ) || s.Contains( "horror" ) || s.Contains( "asylum" ) || s.Contains( "dark" ) || s.Contains( "night" ) || s.Contains( "scary" ) )
			return "Horror";
		if ( s.Contains( "city" ) || s.Contains( "town" ) || s.Contains( "street" ) || s.Contains( "mall" ) || s.Contains( "office" ) || s.Contains( "school" ) || s.Contains( "hotel" ) || s.Contains( "house" ) )
			return "City";
		return "Sandbox";
	}

	public static string ResolveWorkshopThumb( string mapName )
	{
		if ( string.IsNullOrWhiteSpace( mapName ) ) return null;
		mapName = NormalizeMapName( mapName );
		if ( _workshopByIdent.TryGetValue( mapName, out var info ) && !string.IsNullOrEmpty( info.Thumb ) )
			return info.Thumb;
		var alt = ResolveAlternateMapKey( mapName );
		if ( !string.IsNullOrEmpty( alt ) && _workshopByIdent.TryGetValue( alt, out var altInfo ) && !string.IsNullOrEmpty( altInfo.Thumb ) )
			return altInfo.Thumb;
		return null;
	}

	public static string ResolveWorkshopTitle( string mapName )
	{
		if ( string.IsNullOrWhiteSpace( mapName ) ) return DefaultMapTitle;
		mapName = NormalizeMapName( mapName );
		if ( string.Equals( mapName, "random", StringComparison.OrdinalIgnoreCase ) ) return "Random Map";
		if ( _workshopByIdent.TryGetValue( mapName, out var info ) && !string.IsNullOrWhiteSpace( info.Title ) )
			return info.Title;
		if ( TryParseWorkshopSceneId( mapName, out ulong wid ) )
		{
			if ( _workshopIdToTitle.TryGetValue( wid, out var t ) && !string.IsNullOrWhiteSpace( t ) )
				return t;
			if ( _workshopIdToIdent.TryGetValue( wid, out var mappedIdent ) && _workshopByIdent.TryGetValue( mappedIdent, out var mappedInfo ) && !string.IsNullOrWhiteSpace( mappedInfo.Title ) )
				return mappedInfo.Title;
			return $"Workshop #{wid}";
		}
		var alt = ResolveAlternateMapKey( mapName );
		if ( !string.IsNullOrEmpty( alt ) && _workshopByIdent.TryGetValue( alt, out var altInfo ) && !string.IsNullOrWhiteSpace( altInfo.Title ) )
			return altInfo.Title;

		int dot = mapName.IndexOf( '.' );
		if ( dot > 0 && dot < mapName.Length - 1 )
		{
			var shortName = mapName[(dot + 1)..];
			var parts = shortName.Split( '_', StringSplitOptions.RemoveEmptyEntries );
			for ( int i = 0; i < parts.Length; i++ )
			{
				if ( parts[i].Length > 0 )
					parts[i] = char.ToUpperInvariant( parts[i][0] ) + parts[i][1..];
			}
			return string.Join( " ", parts );
		}
		return mapName;
	}

	public static List<string> GetRtvWorkshopMaps()
	{
		EnsureWorkshopMapsLoaded();
		var result = new List<string>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		if ( seen.Add( DefaultMapId ) )
			result.Add( DefaultMapId );
		if ( seen.Add( DefaultClueMapId ) )
			result.Add( DefaultClueMapId );
		foreach ( var m in _workshopMaps )
		{
			if ( !string.IsNullOrWhiteSpace( m.Ident ) && seen.Add( m.Ident ) )
				result.Add( m.Ident );
		}
		foreach ( var m in CuratedWorkshopMaps )
		{
			if ( seen.Add( m.Ident ) )
				result.Add( m.Ident );
		}
		return result;
	}

	protected override void OnAwake()
	{
		_clientScenePrepared = false;
		IsLoadingMap = false;
		LoadingMapTarget = "";
		LoadingStatusText = "";
		SanitizeSceneEnvmapProbes();
	}

	protected override void OnStart()
	{
		SanitizeSceneEnvmapProbes();
		EnsureWorkshopMapsLoaded();
		if ( !Networking.IsHost && !IsBootstrapScene( Scene ) )
		{
			string clientMap = ZGameManager.Current.IsValid() && !string.IsNullOrWhiteSpace( ZGameManager.Current.CurrentMapName )
				? ZGameManager.Current.CurrentMapName
				: ResolveNativeSceneMapName( Scene );
			_ = PrepareLoadedSceneMapAsync( clientMap, isServerBoot: false );
		}
	}

	protected override void OnDestroy()
	{
		_clientScenePrepared = false;
		IsLoadingMap = false;
		LoadingMapTarget = "";
		LoadingStatusText = "";
	}

	public static bool IsNightMapName( string mapName )
	{
		if ( string.IsNullOrEmpty( mapName ) ) return false;
		return mapName.Contains( "night", StringComparison.OrdinalIgnoreCase )
			|| mapName.Contains( "dark", StringComparison.OrdinalIgnoreCase )
			|| mapName.Contains( "dusk", StringComparison.OrdinalIgnoreCase )
			|| mapName.Contains( "horror", StringComparison.OrdinalIgnoreCase );
	}

	public static Texture GetSafeCubemapTexture( bool isNightMap = false )
	{
		var skyMat = Material.Load( isNightMap ? ZModels.SkyDark : ZModels.SkyOvercast );
		return skyMat?.GetTexture( "SkyTexture" )
			?? skyMat?.FirstTexture
			?? Material.Load( ZModels.SkyOvercast )?.FirstTexture
			?? Texture.Load( DefaultCubemapPath );
	}

	public static Color GetEnvmapTintForTod( ZTimeOfDay tod, bool isNightMap = false ) => tod switch
	{
		ZTimeOfDay.OvercastDay => isNightMap ? new Color( 0.22f, 0.26f, 0.34f ) : new Color( 0.75f, 0.78f, 0.82f ),
		ZTimeOfDay.Sunrise => new Color( 0.64f, 0.58f, 0.56f ),
		ZTimeOfDay.Dusk => new Color( 0.42f, 0.36f, 0.40f ),
		ZTimeOfDay.DarkFog => new Color( 0.05f, 0.06f, 0.08f ),
		_ => new Color( 0.12f, 0.15f, 0.22f ) // Night
	};

	/// <summary>
	/// Converts any Realtime or unbaked EnvmapProbe into a static CustomTexture cubemap probe.
	/// Avoids runtime 6-face Cube capture passes that cause Vulkan WRITE_INVALID device-lost crashes
	/// on GTX 1660 SUPER and prevents pitch-black reflections.
	/// </summary>
	public static void EnsureSafeEnvmapProbe( EnvmapProbe env, Texture cubemap = null )
	{
		if ( !env.IsValid() ) return;
		bool needsCustom = env.Mode == EnvmapProbe.EnvmapProbeMode.Realtime
			|| (env.Mode != EnvmapProbe.EnvmapProbeMode.CustomTexture && env.BakedTexture is null && env.Texture is null)
			|| (env.Mode == EnvmapProbe.EnvmapProbeMode.CustomTexture && env.Texture is null);
		if ( needsCustom )
		{
			env.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
			env.Texture = cubemap ?? GetSafeCubemapTexture();
		}
		env.RenderExcludeTags.Add( "player" );
		env.RenderExcludeTags.Add( "localweapon" );
		env.RenderExcludeTags.Add( "localplayerbody" );
	}

	private void SanitizeSceneEnvmapProbes( bool isNightMap = false )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var cube = GetSafeCubemapTexture( isNightMap );
		foreach ( var ep in Scene.GetAllComponents<EnvmapProbe>() )
			EnsureSafeEnvmapProbe( ep, cube );
		// Vulkan GTX 1660 SUPER invariant: ensure zero PointLights/SpotLights cast dynamic shadows
		foreach ( var pl in Scene.GetAllComponents<PointLight>() )
			if ( pl.IsValid() && pl.Shadows ) pl.Shadows = false;
		foreach ( var sl in Scene.GetAllComponents<SpotLight>() )
			if ( sl.IsValid() && sl.Shadows ) sl.Shadows = false;
	}

	public static ZMapLoader FindOrCreate( Scene scene )
	{
		if ( !scene.IsValid() ) return null;
		var existing = scene.GetAllComponents<ZMapLoader>().FirstOrDefault();
		if ( existing.IsValid() ) return existing;
		var gm = ZGameManager.Current;
		if ( gm.IsValid() ) return gm.GameObject.AddComponent<ZMapLoader>();
		var go = new GameObject( true, "ZMapLoader" );
		return go.AddComponent<ZMapLoader>();
	}

	private static string NormalizeMapName( string raw )
	{
		if ( string.IsNullOrWhiteSpace( raw ) ) return DefaultMapId;
		if ( TryParseWorkshopSceneId( raw, out ulong wid ) )
		{
			if ( _workshopIdToIdent.TryGetValue( wid, out var mappedIdent ) && !string.IsNullOrWhiteSpace( mappedIdent ) )
				return mappedIdent;
			return wid.ToString();
		}
		var s = raw.Trim();
		if ( s.EndsWith( ".bsp.scene", StringComparison.OrdinalIgnoreCase ) )
			s = s[..^".bsp.scene".Length];
		else if ( s.EndsWith( ".bsp", StringComparison.OrdinalIgnoreCase ) )
			s = s[..^".bsp".Length];
		return string.IsNullOrWhiteSpace( s ) ? DefaultMapId : s;
	}

	private static BBox? ComputeAddedBounds( List<GameObject> added, BBox? mapInstanceBounds = null )
	{
		if ( mapInstanceBounds.HasValue && mapInstanceBounds.Value.Size.LengthSquared > 64f )
			return mapInstanceBounds;

		bool hasAny = false;
		BBox combined = default;
		foreach ( var root in added )
		{
			if ( !root.IsValid() ) continue;
			var b = root.GetBounds();
			if ( b.Size.LengthSquared < 1f ) continue;
			if ( !hasAny ) { combined = b; hasAny = true; }
			else combined = combined.AddBBox( b );
		}
		return hasAny ? combined : null;
	}

	private static void WireMountedBspInteractables( List<GameObject> added )
	{
		void Walk( GameObject go )
		{
			if ( !go.IsValid() ) return;
			var nameLower = (go.Name ?? "").ToLowerInvariant();
			var mr = go.GetComponent<ModelRenderer>();
			var mdlLower = ((mr.IsValid() ? (mr.Model?.Name ?? mr.Model?.ResourcePath) : null) ?? "").ToLowerInvariant();

			if ( (nameLower.Contains( "prop_door_rotating" ) || nameLower.Contains( "func_door_rotating" ))
				&& go.GetComponentInParent<ZDoor>() is null )
			{
				var doorMr = mr.IsValid() ? mr : go.GetComponentInChildren<ModelRenderer>( true );
				var doorCol = go.GetComponent<Collider>() ?? go.GetComponentInChildren<Collider>( true );
				if ( doorMr.IsValid() || doorCol.IsValid() )
				{
					var doorMdlLower = ((doorMr.IsValid() ? (doorMr.Model?.Name ?? doorMr.Model?.ResourcePath) : null) ?? "").ToLowerInvariant();
					go.Tags.Add( "door" );
					var door = go.AddComponent<ZDoor>();
					door.IsMetal = nameLower.Contains( "metal" ) || nameLower.Contains( "steel" ) || nameLower.Contains( "blast" )
						|| doorMdlLower.Contains( "metal" ) || doorMdlLower.Contains( "steel" ) || doorMdlLower.Contains( "iron" )
						|| doorMdlLower.Contains( "combine" ) || doorMdlLower.Contains( "vault" );
				}
			}

			if ( mr.IsValid() && !string.IsNullOrEmpty( mdlLower ) && go.GetComponent<ZExplosiveProp>() is null )
			{
				bool isFire = FireBarrelModelHints.Any( h => mdlLower.Contains( h, StringComparison.OrdinalIgnoreCase ) );
				bool isShrapnel = !isFire && ShrapnelCanisterModelHints.Any( h => mdlLower.Contains( h, StringComparison.OrdinalIgnoreCase ) );
				if ( isFire || isShrapnel )
				{
					var exp = go.AddComponent<ZExplosiveProp>();
					exp.IsFireBarrel = isFire;
					exp.Health = isFire ? 50f : 45f;
					exp.BlastRadius = isFire ? 320f : 280f;
					if ( isFire && go.GetComponent<ZGasLeak>() is null )
						go.AddComponent<ZGasLeak>();
				}
			}

			if ( mr.IsValid() && !string.IsNullOrEmpty( mdlLower )
				&& go.GetComponent<ZExplosiveProp>() is null
				&& go.GetComponent<ZLootProp>() is null
				&& ZLootPropCatalog.TryMatchMapProp( mdlLower, out int lpSize, out string lpCat, out var lpMat, out float lpHp ) )
			{
				go.Tags.Add( "lootprop" );
				var lp = go.AddComponent<ZLootProp>();
				lp.IsMapProp = true;
				lp.LootSize = lpSize;
				lp.LootCategory = lpCat;
				lp.PropMaterialKind = (int)lpMat;
				lp.PropMaxHealth = lpHp;
			}

			foreach ( var ch in go.Children )
				Walk( ch );
		}

		foreach ( var root in added )
			Walk( root );
	}

	private Vector3 EstimateMapCenter( List<GameObject> added, BBox? mapBounds = null )
	{
		if ( !Scene.IsValid() ) return Vector3.Zero;
		var spawns = Scene.GetAllComponents<SpawnPoint>().Where( s => s.IsValid() && s.Active ).ToList();
		if ( spawns.Count > 0 )
		{
			var sum = Vector3.Zero;
			foreach ( var s in spawns ) sum += s.WorldPosition;
			return sum / spawns.Count;
		}

		var gmodSpawns = new List<Vector3>();
		foreach ( var root in added )
		{
			if ( !root.IsValid() ) continue;
			void FindSpawns( GameObject go )
			{
				if ( !go.IsValid() ) return;
				var n = (go.Name ?? "").ToLowerInvariant();
				if ( n.StartsWith( "info_player_" ) || n.Contains( "hmcd_coop_spawn" ) || n.StartsWith( "info_survivor_position" ) || n.StartsWith( "zb_spawn" ) )
					gmodSpawns.Add( go.WorldPosition );
				foreach ( var ch in go.Children ) FindSpawns( ch );
			}
			FindSpawns( root );
		}
		if ( gmodSpawns.Count > 0 )
		{
			var sum = Vector3.Zero;
			foreach ( var p in gmodSpawns ) sum += p;
			return sum / gmodSpawns.Count;
		}

		if ( mapBounds.HasValue && mapBounds.Value.Size.LengthSquared > 16f )
			return mapBounds.Value.Center;

		var pts = new List<Vector3>( 64 );
		foreach ( var root in added )
		{
			if ( !root.IsValid() ) continue;
			foreach ( var r in root.GetComponentsInChildren<ModelRenderer>( false ) )
			{
				if ( r.Model is null || r.Model.Bounds.Size.LengthSquared < 1f ) continue;
				pts.Add( r.WorldTransform.PointToWorld( r.Model.Bounds.Center ) );
				if ( pts.Count >= 64 ) break;
			}
			if ( pts.Count >= 64 ) break;
		}
		if ( pts.Count == 0 ) return Vector3.Zero;

		var xs = pts.Select( p => p.x ).OrderBy( v => v ).ToList();
		var ys = pts.Select( p => p.y ).OrderBy( v => v ).ToList();
		var zs = pts.Select( p => p.z ).OrderBy( v => v ).ToList();
		var median = new Vector3( xs[xs.Count / 2], ys[ys.Count / 2], zs[zs.Count / 2] );
		var acc = Vector3.Zero;
		int cnt = 0;
		foreach ( var p in pts )
		{
			if ( p.Distance( median ) > 8000f ) continue;
			acc += p;
			cnt++;
		}
		return cnt > 0 ? acc / cnt : median;
	}

	public bool TrySnapToSolidFloor( Vector3 rawPos, out Vector3 groundedPos, float upProbe = 48f, float downDist = 256f )
	{
		groundedPos = rawPos;
		if ( !Scene.IsValid() ) return false;

		var start = rawPos + Vector3.Up * upProbe;
		var end = rawPos + Vector3.Down * downDist;
		var tr = Scene.Trace.Ray( start, end )
			.WithoutTags( "player", "ragdoll", "corpse", "trigger", "effect", "pickup", "weapon", "localweapon" )
			.Run();
		if ( !tr.Hit || tr.StartedSolid || tr.Normal.z < 0.65f )
			return false;

		var floorPos = tr.HitPosition + Vector3.Up * 4f;
		var headTr = Scene.Trace.Ray( floorPos + Vector3.Up * 2f, floorPos + Vector3.Up * 68f )
			.WithoutTags( "player", "ragdoll", "corpse", "trigger", "effect", "pickup", "weapon", "localweapon" )
			.Run();
		if ( headTr.Hit || headTr.StartedSolid )
			return false;

		groundedPos = floorPos;
		return true;
	}
}
