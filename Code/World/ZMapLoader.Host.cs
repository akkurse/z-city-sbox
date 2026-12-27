namespace ZCity;

public sealed partial class ZMapLoader
{
	public readonly record struct ZResolvedMapTarget(
		bool Ok,
		string EngineTarget,
		string DisplayIdent,
		ulong WorkshopId,
		string Title,
		string Error );

	/// <summary>
	/// Resolves any admin/RTV map input (numeric Workshop ID, workshop:// URI, Steam Workshop URL,
	/// s&amp;box package ident like "facepunch.construct", or mounted .scene/.vpk path) into a
	/// verified SceneLoadOptions target BEFORE calling Game.ChangeSceneAsync, so invalid maps never
	/// kick connected players out of the current scene.
	/// </summary>
	public static async Task<ZResolvedMapTarget> ResolveMapTargetAsync( string rawInput )
	{
		if ( string.IsNullOrWhiteSpace( rawInput ) )
			return new( false, "", "", 0, "", "Не указана карта." );

		string trimmed = rawInput.Trim();
		if ( string.Equals( trimmed, "zcity_block", StringComparison.OrdinalIgnoreCase )
			|| trimmed.Contains( "zcity_block.scene", StringComparison.OrdinalIgnoreCase )
			|| trimmed.Contains( "map_startup.scene", StringComparison.OrdinalIgnoreCase ) )
		{
			return new( false, "", "", 0, "", "Встроенная карта отключена — выберите карту из Steam Workshop." );
		}

		ulong wid = 0;
		string engineTarget = "";
		string displayIdent = "";
		string title = "";

		// Case 1: Numeric Workshop ID, workshop://<id>, or Steam Workshop URL
		if ( TryParseWorkshopSceneId( trimmed, out wid ) )
		{
			engineTarget = $"workshop://{wid}";
			displayIdent = NormalizeMapNamePublic( wid.ToString() );
			title = ResolveWorkshopTitle( displayIdent );
		}
		// Case 2: Mounted .scene / .vpk / .vmap path (e.g. from Game.Overlay.ShowMapSelector)
		else if ( IsMapAssetPath( trimmed ) )
		{
			engineTarget = trimmed;
			displayIdent = NormalizeMapNamePublic( trimmed );
			title = ResolveWorkshopTitle( displayIdent );
		}
		// Case 3: s&box package ident (org.mapname)
		else if ( IsWorkshopMapIdent( trimmed ) )
		{
			displayIdent = NormalizeMapNamePublic( trimmed );
			wid = ResolveKnownWorkshopId( displayIdent );
			title = ResolveWorkshopTitle( displayIdent );

			Package pkg = null;
			try
			{
				pkg = await Package.FetchAsync( displayIdent, false );
			}
			catch ( Exception ex )
			{
				Log.Warning( $"[Z-City] Package.FetchAsync('{displayIdent}') failed: {ex.Message}" );
			}

			if ( pkg is not null )
			{
				if ( !string.IsNullOrWhiteSpace( pkg.FullIdent ) )
					displayIdent = pkg.FullIdent.Trim();
				if ( !string.IsNullOrWhiteSpace( pkg.Title ) )
					title = pkg.Title.Trim();
				if ( pkg.WorkshopId > 0 )
					wid = pkg.WorkshopId;
				RegisterMapAlias( displayIdent, wid, title, pkg.Thumb );
			}

			if ( wid > 0 )
			{
				engineTarget = $"workshop://{wid}";
			}
			else if ( pkg is not null && !string.IsNullOrWhiteSpace( pkg.PrimaryAsset ) && IsMapAssetPath( pkg.PrimaryAsset ) )
			{
				engineTarget = pkg.PrimaryAsset.Trim();
			}
			else
			{
				return new( false, "", displayIdent, 0, title, $"Не удалось найти Workshop ID для карты '{displayIdent}'." );
			}
		}
		else
		{
			return new( false, "", trimmed, 0, trimmed, $"Неверный формат карты '{trimmed}'. Укажите Workshop ID (например 3819060209) или ident (org.mapname)." );
		}

		// Pre-validate with SceneLoadOptions.SetScene BEFORE calling Game.ChangeSceneAsync
		// (Game.ChangeSceneAsync internally awaits ExistsAsync() before broadcasting LoadSceneBeginMsg to clients)
		var opts = new SceneLoadOptions
		{
			IsAdditive = false,
			DeleteEverything = false,
			ShowLoadingScreen = true
		};
		if ( !opts.SetScene( engineTarget ) )
			return new( false, engineTarget, displayIdent, wid, title, $"Движок отклонил путь карты '{engineTarget}'." );

		return new( true, engineTarget, displayIdent, wid, string.IsNullOrWhiteSpace( title ) ? ResolveWorkshopTitle( displayIdent ) : title, "" );
	}

	/// <summary>
	/// Executes a native multiplayer scene transition via Game.ChangeSceneAsync.
	/// Broadcasts LoadSceneBeginMsg to all connected clients, registers Workshop requirements
	/// for both connected and late-joining clients, mounts VPKs via Scene.CreateMapLoader,
	/// and additively attaches SystemScene (scenes/system.scene).
	/// </summary>
	public static async Task<bool> ExecuteNativeSceneChangeAsync( ZResolvedMapTarget resolved )
	{
		if ( !Networking.IsHost || !resolved.Ok || string.IsNullOrWhiteSpace( resolved.EngineTarget ) )
			return false;

		var opts = new SceneLoadOptions
		{
			IsAdditive = false,
			DeleteEverything = false,
			ShowLoadingScreen = true
		};
		if ( !opts.SetScene( resolved.EngineTarget ) )
			return false;

		LaunchArguments.Map = !string.IsNullOrWhiteSpace( resolved.DisplayIdent )
			? resolved.DisplayIdent
			: resolved.EngineTarget;

		Log.Info( $"[Z-City] Executing native Game.ChangeSceneAsync -> {resolved.EngineTarget} (ident='{resolved.DisplayIdent}', wid={resolved.WorkshopId})" );
		return await Game.ChangeSceneAsync( opts );
	}

	private async Task RegenerateNavMeshAsync()
	{
		try
		{
			if ( Scene.IsValid() && Scene.NavMesh is not null )
			{
				Scene.NavMesh.IsEnabled = true;
				await Scene.NavMesh.Generate( Scene.PhysicsWorld );
			}
		}
		catch { }
	}

	private static ZSpawnKind ClassifySpawnName( string nameLower, int index )
	{
		if ( (nameLower.Contains( "terrorist" ) && !nameLower.Contains( "counter" ))
			|| nameLower.Contains( "rebel" ) || nameLower.Contains( "axis" ) || nameLower.Contains( "_red" ) )
			return ZSpawnKind.TeamA;
		if ( nameLower.Contains( "counter" ) || nameLower.Contains( "combine" )
			|| nameLower.Contains( "allies" ) || nameLower.Contains( "_blue" ) )
			return ZSpawnKind.TeamB;
		return index % 2 == 0 ? ZSpawnKind.TeamA : ZSpawnKind.TeamB;
	}

	private static bool HasNearbyPoint( List<Vector3> pts, Vector3 pos, float minDist )
	{
		float minSq = minDist * minDist;
		for ( int i = 0; i < pts.Count; i++ )
		{
			if ( pts[i].DistanceSquared( pos ) < minSq ) return true;
		}
		return false;
	}

	/// <summary>
	/// Applies the admin's manually placed per-map custom spawn points to the active scene.
	/// Automatically disables auto-generated fallback spawns for any kind that has custom points
	/// (and disables all auto loot points as soon as any custom loot point is placed).
	/// </summary>
	public static void RebuildCustomSpawnsInScene( Scene scene, List<ZCustomSpawnRecord> records )
	{
		if ( !scene.IsValid() ) return;

		foreach ( var old in scene.Children.Where( c => c.IsValid() && c.Name == "CustomSpawnPoints" ).ToArray() )
		{
			old.Name = "_Destroying_CustomSpawnPoints";
			old.Enabled = false;
			old.Destroy();
		}

		var customKinds = new HashSet<ZSpawnKind>();
		var customSimpleKinds = new HashSet<ZSpawnKind>();
		bool hasCustomLoot = false;

		if ( records is { Count: > 0 } )
		{
			var folder = new GameObject( true, "CustomSpawnPoints" ) { NetworkMode = NetworkMode.Never };
			for ( int i = 0; i < records.Count; i++ )
			{
				var r = records[i];
				if ( r is null ) continue;
				var kind = ZCustomSpawnStore.NormalizeToSimpleKind( r.SpawnKind );
				customKinds.Add( kind );
				customSimpleKinds.Add( kind );
				if ( kind is ZSpawnKind.LootAny or ZSpawnKind.LootMed or ZSpawnKind.LootFood or ZSpawnKind.LootWeapon or ZSpawnKind.LootArmor )
					hasCustomLoot = true;

				var go = new GameObject( true, $"Custom_{kind}_{i + 1}" ) { NetworkMode = NetworkMode.Never };
				go.Parent = folder;
				go.WorldPosition = r.Position;
				go.WorldRotation = r.Rotation;
				var zp = go.AddComponent<ZSpawnPoint>();
				zp.Kind = kind;
				zp.Label = $"#{i + 1}";
			}
		}

		// Re-enable or disable auto fallback spawns per customized category so custom Homicide / Team 1 / Team 2 points strictly win!
		var autoFolder = scene.Children.FirstOrDefault( c => c.IsValid() && c.Name == "AutoSpawnPoints" );
		if ( autoFolder.IsValid() )
		{
			foreach ( var ch in autoFolder.Children )
			{
				if ( !ch.IsValid() ) continue;
				var zp = ch.GetComponent<ZSpawnPoint>( true );
				if ( !zp.IsValid() ) continue;
				bool isLoot = zp.Kind is ZSpawnKind.LootAny or ZSpawnKind.LootMed or ZSpawnKind.LootFood or ZSpawnKind.LootWeapon or ZSpawnKind.LootArmor;
				var zpSimple = ZCustomSpawnStore.NormalizeToSimpleKind( zp.Kind );
				bool overridden = customKinds.Contains( zp.Kind ) || customSimpleKinds.Contains( zpSimple ) || (isLoot && hasCustomLoot);
				ch.Enabled = !overridden;
			}
		}

		MapLoadRevision++;
	}

	public int EnsureSpawnPoints( BBox? mapBounds = null )
	{
		if ( !Scene.IsValid() ) return 0;
		var existing = Scene.GetAllComponents<ZSpawnPoint>().Count( s => s.IsValid() && s.Active );
		if ( existing > 0 ) return existing;

		foreach ( var old in Scene.Children.Where( c => c.IsValid() && c.Name == "AutoSpawnPoints" ).ToArray() )
		{
			old.Name = "_Destroying_AutoSpawnPoints";
			old.Enabled = false;
			old.Destroy();
		}

		var folder = new GameObject( true, "AutoSpawnPoints" ) { NetworkMode = NetworkMode.Never };
		int created = 0;
		var spawnedPositions = new List<Vector3>();
		var bombTargets = new List<Vector3>();

		// 1. Standard s&box SpawnPoints from the Workshop map — ALWAYS floor-validated!
		var engineSpawns = Scene.GetAllComponents<SpawnPoint>().Where( s => s.IsValid() && s.Active ).ToList();
		foreach ( var sp in engineSpawns )
		{
			if ( !TrySnapToSolidFloor( sp.WorldPosition, out var pos, upProbe: 48f, downDist: 256f ) ) continue;
			if ( HasNearbyPoint( spawnedPositions, pos, 16f ) ) continue;
			var n = (sp.GameObject?.Name ?? "").ToLowerInvariant();
			var kind = ClassifySpawnName( n, created );
			AddPoint( folder, pos, sp.WorldRotation, kind );
			AddPoint( folder, pos, sp.WorldRotation, ZSpawnKind.Player );
			spawnedPositions.Add( pos );
			created++;
		}

		// 2. Classic entity spawn names (info_player_*, zb_spawn, ttt_random_weapon, func_bomb_target)
		foreach ( var go in Scene.GetAllObjects( true ) )
		{
			if ( !go.IsValid() ) continue;
			var n = go.Name.ToLowerInvariant();
			if ( n.StartsWith( "func_bomb_target" ) )
			{
				var bounds = go.GetBounds();
				var bPos = bounds.Size.LengthSquared > 1f ? bounds.Center : (go.WorldPosition + Vector3.Up * 8f);
				if ( TrySnapToSolidFloor( bPos, out var gbPos ) ) bombTargets.Add( gbPos );
				continue;
			}
			if ( n.StartsWith( "ttt_random_weapon" ) || n.StartsWith( "ttt_random_ammo" ) )
			{
				if ( TrySnapToSolidFloor( go.WorldPosition, out var lPos ) )
					AddPoint( folder, lPos + Vector3.Up * 4f, go.WorldRotation, ZSpawnKind.LootAny );
				continue;
			}
			if ( !(n.StartsWith( "info_player_" ) || n.Contains( "hmcd_coop_spawn" ) || n.StartsWith( "info_survivor_position" ) || n.StartsWith( "zb_spawn" )) )
				continue;

			if ( !TrySnapToSolidFloor( go.WorldPosition, out var pos, upProbe: 48f, downDist: 256f ) ) continue;
			if ( HasNearbyPoint( spawnedPositions, pos, 16f ) ) continue;
			var kind = ClassifySpawnName( n, created );
			AddPoint( folder, pos, go.WorldRotation, kind );
			AddPoint( folder, pos, go.WorldRotation, ZSpawnKind.Player );
			spawnedPositions.Add( pos );
			created++;
		}

		var addedRoots = Scene.Children.Where( c => c.IsValid() && c.Tags.Has( "zcity_map" ) ).ToList();
		var center = EstimateMapCenter( addedRoots, mapBounds );

		// 3. NavMesh-first indoor fallback spawns
		if ( created == 0 && Scene.NavMesh is { IsEnabled: true } )
		{
			float navRadius = mapBounds.HasValue && mapBounds.Value.Size.LengthSquared > 64f
				? Math.Clamp( MathF.Max( mapBounds.Value.Size.x, mapBounds.Value.Size.y ) * 0.45f, 800f, 3600f )
				: 1800f;
			for ( int i = 0; i < 96 && created < 24; i++ )
			{
				Vector3? navPt = null;
				try { navPt = Scene.NavMesh.GetRandomPoint( center, navRadius ); } catch { }
				if ( !navPt.HasValue ) break;
				if ( !TrySnapToSolidFloor( navPt.Value, out var pos, upProbe: 24f, downDist: 128f ) ) continue;
				if ( HasNearbyPoint( spawnedPositions, pos, 96f ) ) continue;

				var kind = pos.x < center.x - 160f ? ZSpawnKind.TeamA : pos.x > center.x + 160f ? ZSpawnKind.TeamB : ZSpawnKind.Player;
				AddPoint( folder, pos, Rotation.Identity, kind );
				if ( kind != ZSpawnKind.Player )
					AddPoint( folder, pos, Rotation.Identity, ZSpawnKind.Player );
				spawnedPositions.Add( pos );
				created++;
			}
		}

		// 4. Multi-height downward grid scan across actual map bounds
		if ( created == 0 )
		{
			float halfX = 1400f, halfY = 1400f;
			float[] probeZs;
			if ( mapBounds.HasValue && mapBounds.Value.Size.LengthSquared > 64f )
			{
				var b = mapBounds.Value;
				halfX = Math.Clamp( b.Size.x * 0.42f, 400f, 3200f );
				halfY = Math.Clamp( b.Size.y * 0.42f, 400f, 3200f );
				probeZs = [ b.Center.z + 180f, b.Mins.z + b.Size.z * 0.35f, b.Maxs.z - 24f ];
			}
			else
			{
				probeZs = [ center.z + 240f, center.z + 750f ];
			}

			float stepX = MathF.Max( halfX / 5f, 180f );
			float stepY = MathF.Max( halfY / 5f, 180f );
			foreach ( float pz in probeZs )
			{
				for ( float dx = -halfX; dx <= halfX && created < 24; dx += stepX )
				{
					for ( float dy = -halfY; dy <= halfY && created < 24; dy += stepY )
					{
						var start = new Vector3( center.x + dx, center.y + dy, pz );
						var tr = Scene.Trace.Ray( start, start + Vector3.Down * 2600f )
							.WithoutTags( "player", "ragdoll", "corpse", "trigger", "effect", "pickup", "weapon", "localweapon" )
							.Run();
						if ( !tr.Hit || tr.StartedSolid || tr.Normal.z <= 0.72f ) continue;

						var pos = tr.HitPosition + Vector3.Up * 4f;
						if ( HasNearbyPoint( spawnedPositions, pos, 96f ) ) continue;

						var headTr = Scene.Trace.Ray( pos + Vector3.Up * 2f, pos + Vector3.Up * 68f )
							.WithoutTags( "player", "ragdoll", "corpse", "trigger", "effect", "pickup", "weapon", "localweapon" )
							.Run();
						if ( headTr.Hit || headTr.StartedSolid ) continue;

						var kind = dx < -180f ? ZSpawnKind.TeamA : dx > 180f ? ZSpawnKind.TeamB : ZSpawnKind.Player;
						AddPoint( folder, pos, Rotation.Identity, kind );
						if ( kind != ZSpawnKind.Player )
							AddPoint( folder, pos, Rotation.Identity, ZSpawnKind.Player );
						spawnedPositions.Add( pos );
						created++;
					}
				}
				if ( created >= 6 ) break;
			}
		}

		// NEVER fall back to ungrounded (0, 0, 32) in empty void!
		if ( created == 0 )
		{
			folder.Destroy();
			return 0;
		}

		// Add sparse fallback loot, police, zombie & bomb anchors (8-10 loot anchors max so maps aren't flooded)
		var playerPts = Scene.GetAllComponents<ZSpawnPoint>()
			.Where( s => s.IsValid() && s.Active && s.Kind == ZSpawnKind.Player )
			.ToList();
		if ( playerPts.Count == 0 )
			playerPts = Scene.GetAllComponents<ZSpawnPoint>().Where( s => s.IsValid() && s.Active ).ToList();

		int existingLoot = Scene.GetAllComponents<ZSpawnPoint>().Count( s => s.IsValid() && s.Active && s.Kind is ZSpawnKind.LootAny or ZSpawnKind.LootMed or ZSpawnKind.LootFood );
		if ( existingLoot < 8 && playerPts.Count > 0 )
		{
			var lootPositions = new List<Vector3>();
			int targetLoot = Math.Clamp( playerPts.Count, 8, 10 ) - existingLoot;
			for ( int i = 0; i < targetLoot; i++ )
			{
				var anchor = playerPts[(i * Math.Max( 1, playerPts.Count / targetLoot )) % playerPts.Count].WorldPosition;
				Vector3 lootPos = anchor;
				bool placed = false;

				if ( Scene.NavMesh is { IsEnabled: true } )
				{
					for ( int attempt = 0; attempt < 4; attempt++ )
					{
						Vector3? navPt = null;
						try { navPt = Scene.NavMesh.GetRandomPoint( anchor, 320f ); } catch { }
						if ( !navPt.HasValue ) break;
						float dist = navPt.Value.Distance( anchor );
						if ( dist >= 90f && !HasNearbyPoint( lootPositions, navPt.Value, 120f ) && TrySnapToSolidFloor( navPt.Value, out var glPos, 24f, 128f ) )
						{
							lootPos = glPos;
							placed = true;
							break;
						}
					}
				}

				if ( !placed )
				{
					float ang = Game.Random.Float( 0f, MathF.PI * 2f );
					float rad = Game.Random.Float( 100f, 260f );
					var origin = anchor + Vector3.Up * 24f;
					var offset = new Vector3( MathF.Cos( ang ) * rad, MathF.Sin( ang ) * rad, 0f );
					var wallTr = Scene.Trace.Ray( origin, origin + offset ).WithoutTags( "player", "trigger", "effect", "pickup" ).Run();
					var horiz = wallTr.Hit ? wallTr.HitPosition - offset.Normal * 14f : (origin + offset);
					var floorTr = Scene.Trace.Ray( horiz, horiz + Vector3.Down * 160f ).WithoutTags( "player", "trigger", "effect", "pickup" ).Run();
					lootPos = floorTr.Hit && !floorTr.StartedSolid ? (floorTr.HitPosition + Vector3.Up * 4f) : anchor;
				}

				lootPositions.Add( lootPos );
				AddPoint( folder, lootPos, Rotation.Identity, i % 4 == 0 ? ZSpawnKind.LootMed : ZSpawnKind.LootAny );
			}
		}

		Vector3 siteA = bombTargets.Count >= 1 ? bombTargets[0] : (playerPts.Count >= 1 ? playerPts[0].WorldPosition : Vector3.Zero);
		Vector3 siteB = bombTargets.Count >= 2 ? bombTargets[1] : (playerPts.Count >= 2 ? playerPts[^1].WorldPosition : siteA);
		if ( bombTargets.Count < 2 && playerPts.Count >= 2 )
		{
			float bestDistSq = -1f;
			int maxCheck = Math.Min( playerPts.Count, 32 );
			for ( int i = 0; i < maxCheck; i++ )
			{
				for ( int j = i + 1; j < maxCheck; j++ )
				{
					float dSq = playerPts[i].WorldPosition.DistanceSquared( playerPts[j].WorldPosition );
					if ( dSq > bestDistSq )
					{
						bestDistSq = dSq;
						siteA = playerPts[i].WorldPosition;
						siteB = playerPts[j].WorldPosition;
					}
				}
			}
		}

		if ( playerPts.Count >= 1 )
		{
			AddPoint( folder, siteA, Rotation.Identity, ZSpawnKind.BombSiteA );
			AddPoint( folder, siteA, Rotation.Identity, ZSpawnKind.Police );
		}
		if ( playerPts.Count >= 2 || bombTargets.Count >= 2 )
		{
			AddPoint( folder, siteB, Rotation.Identity, ZSpawnKind.BombSiteB );
			AddPoint( folder, siteB, Rotation.Identity, ZSpawnKind.Zombie );
		}

		return created;
	}

	private static void AddPoint( GameObject parent, Vector3 pos, Rotation rot, ZSpawnKind kind )
	{
		var go = new GameObject( true, $"Auto_{kind}" ) { NetworkMode = NetworkMode.Never };
		go.Parent = parent;
		go.WorldPosition = pos;
		go.WorldRotation = rot;
		var zp = go.AddComponent<ZSpawnPoint>();
		zp.Kind = kind;
	}
}
