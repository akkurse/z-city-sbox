namespace ZCity;

public sealed partial class ZGameManager
{
	private static readonly string[] WildWestBystanderGuns =
	[
		"weapon_winchester", "weapon_revolver2", "weapon_doublebarrel", "weapon_doublebarrel_short"
	];

	// Exact 16 weapons from gamemodes/zcity/gamemode/modes/defense/sv_defense_config.lua:48-65
	private static readonly string[] DefenseWeapons =
	[
		"weapon_akm", "weapon_ar15", "weapon_akmwreked", "weapon_osipr",
		"weapon_sg552", "weapon_ak74u", "weapon_mp7", "weapon_uzi",
		"weapon_vector", "weapon_p90", "weapon_m249", "weapon_sr25",
		"weapon_svd", "weapon_m590a1", "weapon_remington870", "weapon_xm1014"
	];

	// Exact GangWars weapon pool from gamemodes/zcity/gamemode/modes/gwars/sv_gwars.lua:62-93
	private static readonly string[] GangWarsWeapons =
	[
		"weapon_cz75", "weapon_deagle", "weapon_glock17", "weapon_glock18c",
		"weapon_revolver2", "weapon_hk_usp", "weapon_p22", "weapon_doublebarrel_short",
		"weapon_skorpion", "weapon_mac11"
	];

	// Exact CrisisResponse suspect pistols (sv_criresp.lua:203-213)
	private static readonly string[] CrisisSuspectPistols =
	[
		"weapon_tokarev", "weapon_glock17", "weapon_revolver2", "weapon_p22",
		"weapon_hk_usp", "weapon_cz75", "weapon_makarov", "weapon_m45"
	];

	// Exact CrisisResponse SWAT primaries (sh_criresp.lua:36-42)
	private static readonly (string Weapon, string[] Atts)[] CrisisSwatPrimaries =
	[
		("weapon_m4a1", [ "holo15", "grip3", "laser4" ]),
		("weapon_hk416", [ "holo15", "grip3", "laser4" ]),
		("weapon_p90", [ "holo16" ]),
		("weapon_mp7", [ "holo14" ]),
		("weapon_m4a1", [ "optic2", "grip3", "supressor7" ])
	];

	// Exact Riot weapon/consumable pools (sv_riot.lua:9-27)
	private static readonly string[] RiotMelees =
	[
		"weapon_leadpipe", "weapon_brick", "weapon_hammer", "weapon_pocketknife",
		"weapon_pan", "weapon_hg_shovel", "weapon_bat"
	];

	private static readonly string[] RiotConsumables =
	[
		"weapon_bigconsumable", "weapon_smallconsumable", "weapon_ducttape",
		"weapon_matches", "weapon_bandage_sh", "weapon_hg_smokenade_tpik", "weapon_hg_shuriken"
	];

	// Curated DM loadouts (sv_dm.lua:112-133)
	private sealed record DmLoadout( string Primary, int AmmoMags, string Secondary, int Ammo2Mags, string[] Atts, string[] Armor, string Melee = null, bool NoGrenade = false );
	private static readonly DmLoadout[] DmLoadouts =
	[
		new( "weapon_ak74u", 3, null, 0, [ "holo6" ], [ "vest1", "helmet1" ] ),
		new( "weapon_winchester", 4, null, 0, [], [ "vest3", "helmet1" ] ),
		new( "weapon_sks", 4, null, 0, [ "holo6" ], [ "vest3", "helmet1" ] ),
		new( "weapon_mini14", 4, null, 0, [ "holo6" ], [ "vest3", "helmet1" ] ),
		new( "weapon_ac556", 3, null, 0, [ "holo4" ], [ "vest3", "helmet1" ] ),
		new( "weapon_ar15", 3, "weapon_cz75", 2, [ "holo1", "grip1" ], [ "vest3", "helmet1" ] ),
		new( "weapon_akm", 3, "weapon_px4beretta", 2, [ "holo6" ], [ "vest3", "helmet1" ] ),
		new( "weapon_m4a1", 3, "weapon_p22", 2, [ "holo1", "grip1" ], [ "vest3", "helmet1" ] ),
		new( "weapon_mp5", 3, "weapon_revolver2", 2, [ "supressor4" ], [ "vest3", "helmet1" ] ),
		new( "weapon_sks", 4, "weapon_flintlock", 3, [], [ "vest3", "helmet1" ] ),
		new( "weapon_winchester", 4, "weapon_cz75", 2, [], [ "vest3", "helmet1" ] ),
		new( "weapon_mini14", 3, "weapon_px4beretta", 2, [ "holo6" ], [ "vest3", "helmet1" ] ),
		new( "weapon_hg_bow", 5, null, 0, [], [ "helmet1" ], "weapon_pocketknife", true ),
		new( "weapon_musket", 10, "weapon_flintlock", 6, [], [ "vest2", "helmet1" ], "weapon_pocketknife" ),
		new( "weapon_m4a1", 3, "weapon_glock17", 2, [ "holo4" ], [ "vest4", "helmet1" ] )
	];

	private static readonly string[] DmGrenades =
	[
		"weapon_hg_rgd_tpik", "weapon_hg_pipebomb_tpik", "weapon_hg_smokenade_tpik", "weapon_hg_flashbang_tpik"
	];

	private static readonly string[] DmMelees = [ "weapon_melee", "weapon_pocketknife" ];

	// ---- Exact GitHub Z-City Mode Rotation (sv_roundsystem.lua + modes/*/sv_*.lua) ----
	private bool IsHl2CampaignMap()
	{
		var m = (CurrentMapName ?? "").ToLowerInvariant();
		return m.StartsWith( "d1_" ) || m.StartsWith( "d2_" ) || m.StartsWith( "d3_" )
			|| m.StartsWith( "ep1_" ) || m.StartsWith( "ep2_" );
	}

	private float ComputeMapWorldSize()
	{
		var pts = GetCachedActiveSpawns();
		float maxDistSq = 0f;
		for ( int i = 0; i < pts.Count; i++ )
		{
			var pi = pts[i].WorldPosition;
			for ( int j = i + 1; j < pts.Count; j++ )
			{
				float d2 = (pi - pts[j].WorldPosition).LengthSquared;
				if ( d2 > maxDistSq ) maxDistSq = d2;
			}
		}
		float size = MathF.Sqrt( maxDistSq );
		var m = (CurrentMapName ?? "").ToLowerInvariant();
		if ( m.Contains( "smallotown" ) || m.Contains( "smalltown" ) )
			size = MathF.Max( size + 5000f, BigMapThreshold );
		return size;
	}

	private List<(RotationEntry Entry, float Weight)> BuildWeightedRotationPool( int activePlayers, IReadOnlyList<ZGameModeId> recentHistory, bool? cachedIsBigMap = null )
	{
		var pool = new List<(RotationEntry Entry, float Weight)>( 12 );
		if ( IsHl2CampaignMap() )
		{
			pool.Add( (new RotationEntry( ZGameModeId.Coop ), 1.0f) );
			return pool;
		}

		bool isBigMap = cachedIsBigMap ?? (ComputeMapWorldSize() >= BigMapThreshold);
		var spawns = GetCachedActiveSpawns();
		bool hasTeamA = false, hasTeamB = false, hasBombSites = false;
		for ( int i = 0; i < spawns.Count; i++ )
		{
			switch ( spawns[i].Kind )
			{
				case ZSpawnKind.TeamA:
				case ZSpawnKind.CrisisSuspect: hasTeamA = true; break;
				case ZSpawnKind.TeamB: hasTeamB = true; break;
				case ZSpawnKind.BombSiteA:
				case ZSpawnKind.BombSiteB: hasBombSites = true; break;
			}
		}

		// Homicide submodes (sv_homicide.lua:256-548)
		if ( !isBigMap )
		{
			pool.Add( (new RotationEntry( ZGameModeId.Homicide, ZHomicideSubMode.Standard ), 0.20f) );
			pool.Add( (new RotationEntry( ZGameModeId.Homicide, ZHomicideSubMode.WildWest ), 0.05f) );
			pool.Add( (new RotationEntry( ZGameModeId.Homicide, ZHomicideSubMode.GunFreeZone ), 0.05f) );
		}
		else
		{
			pool.Add( (new RotationEntry( ZGameModeId.Homicide, ZHomicideSubMode.StateOfEmergency ), 0.20f) );
		}

		// Counter-Strike (sv_cstrike.lua:11-27, 37-46): inherits tdm Chance = 0.04, 5-round cooldown
		bool cstrikeOnCooldown = false;
		if ( recentHistory is not null && recentHistory.Count > 0 )
		{
			int start = Math.Max( 0, recentHistory.Count - CStrikeCooldownRounds );
			for ( int i = start; i < recentHistory.Count; i++ )
			{
				if ( recentHistory[i] == ZGameModeId.CStrike ) { cstrikeOnCooldown = true; break; }
			}
		}
		if ( !cstrikeOnCooldown && hasTeamA && hasTeamB && hasBombSites )
			pool.Add( (new RotationEntry( ZGameModeId.CStrike ), 0.04f) );

		// Deathmatch (sv_dm.lua:11-12) & Superfighters 3D (sv_sfd.lua:11-12)
		pool.Add( (new RotationEntry( ZGameModeId.DM ), 0.04f) );
		pool.Add( (new RotationEntry( ZGameModeId.Superfighters ), 0.04f) );

		// Riot (sv_riot.lua:6-7, 204-218): requires >= 5 active players
		if ( activePlayers >= 5 )
			pool.Add( (new RotationEntry( ZGameModeId.Riot ), 0.03f) );

		// Gang Wars (sv_gwars.lua:4, 7)
		pool.Add( (new RotationEntry( ZGameModeId.GangWars ), 0.02f) );

		// Big-map-only modes (ForBigMaps = true: HL2DM, TDM)
		if ( isBigMap )
		{
			pool.Add( (new RotationEntry( ZGameModeId.HL2DM ), 0.05f) );
			pool.Add( (new RotationEntry( ZGameModeId.TDM ), 0.04f) );
		}

		// Explicitly excluded from normal rotation:
		// Sandbox (admin/dev), HomicideFear (CanLaunch=false), Pathowogen (CanLaunch=false), ScugArena (Chance=0),
		// CrisisResponse (removed from auto-rotation), Defense (removed from auto-rotation).
		return pool;
	}

	private static RotationEntry RollWeightedRotationEntry( List<(RotationEntry Entry, float Weight)> pool )
	{
		if ( pool is null || pool.Count == 0 )
			return new RotationEntry( ZGameModeId.Homicide, ZHomicideSubMode.Standard );
		float total = 0f;
		foreach ( var (_, w) in pool ) total += w;
		float roll = Game.Random.Float( 0f, MathF.Max( 0.0001f, total ) );
		float acc = 0f;
		foreach ( var (entry, w) in pool )
		{
			acc += w;
			if ( roll <= acc ) return entry;
		}
		return pool[^1].Entry;
	}

	private bool CanEntryLaunchNow( RotationEntry e, int activePlayers )
	{
		if ( e.Mode == ZGameModeId.Riot && activePlayers < 5 ) return false;
		if ( e.Mode is ZGameModeId.Sandbox or ZGameModeId.CrisisResponse or ZGameModeId.Defense ) return false;
		return true;
	}

	private void RerollRotationQueue()
	{
		_rotationQueue.Clear();
		_rotationMapName = CurrentMapName ?? "";
		int activePlayers = Math.Max( MinPlayersToStart, CountActiveNonSpectators() );
		bool isBigMap = ComputeMapWorldSize() >= BigMapThreshold;
		var history = new List<ZGameModeId>( _recentModes );
		for ( int i = 0; i < 20; i++ )
		{
			var pool = BuildWeightedRotationPool( activePlayers, history, isBigMap );
			var picked = RollWeightedRotationEntry( pool );
			_rotationQueue.Add( picked );
			history.Add( picked.Mode );
		}
	}

	private void InitializeInitialRotation()
	{
		_rotationQueue.Clear();
		_recentModes.Clear();
		_manualNextModeOverride = false;
		_rotationMapName = CurrentMapName ?? "";

		if ( IsHl2CampaignMap() )
		{
			ModeId = ZGameModeId.Coop;
			HomicideSubMode = ZHomicideSubMode.Standard;
		}
		else
		{
			// Exact sv_roundsystem.lua:30 — default starting mode is Homicide (Standard on regular maps, SOE on big maps)
			ModeId = ZGameModeId.Homicide;
			HomicideSubMode = ComputeMapWorldSize() >= BigMapThreshold ? ZHomicideSubMode.StateOfEmergency : ZHomicideSubMode.Standard;
		}

		_recentModes.Add( ModeId );
		RerollRotationQueue();
		if ( _rotationQueue.Count > 0 )
		{
			var next = _rotationQueue[0];
			_rotationQueue.RemoveAt( 0 );
			NextModeId = next.Mode;
			_nextHomicideSubMode = next.HomicideSub;
		}
		else
		{
			NextModeId = ModeId;
			_nextHomicideSubMode = HomicideSubMode;
		}
	}

	private void AdvanceNextRotationMode()
	{
		if ( ModeId == ZGameModeId.Sandbox ) return;
		if ( ModeId == ZGameModeId.CStrike && CStrikeRoundIndex > 0 && CStrikeRoundIndex < 5 )
		{
			// Exact sv_cstrike.lua:52-56 — keep CStrike active across all 5 rounds of a match
			NextModeId = ZGameModeId.CStrike;
			return;
		}
		if ( _manualNextModeOverride ) return;

		if ( ZConVars.AdminToolsEnabled
			&& !string.IsNullOrWhiteSpace( ZConVars.ForceMode )
			&& !string.Equals( ZConVars.ForceMode, "random", StringComparison.OrdinalIgnoreCase )
			&& Enum.TryParse<ZGameModeId>( ZConVars.ForceMode.Trim(), true, out var forced ) )
		{
			NextModeId = forced;
			return;
		}

		if ( IsHl2CampaignMap() )
		{
			NextModeId = ZGameModeId.Coop;
			return;
		}

		if ( _rotationQueue.Count == 0 || !string.Equals( _rotationMapName, CurrentMapName, StringComparison.OrdinalIgnoreCase ) )
			RerollRotationQueue();

		int activePlayers = ZPlayerData.All().Count( p => !p.IsSpectator );
		RotationEntry? chosen = null;
		while ( _rotationQueue.Count > 0 )
		{
			var cand = _rotationQueue[0];
			_rotationQueue.RemoveAt( 0 );
			if ( CanEntryLaunchNow( cand, activePlayers ) )
			{
				chosen = cand;
				break;
			}
		}

		var next = chosen ?? RollWeightedRotationEntry( BuildWeightedRotationPool( activePlayers, _recentModes ) );
		NextModeId = next.Mode;
		_nextHomicideSubMode = next.HomicideSub;
	}

	private void SetupModeRolesAndSpawn()
	{
		var players = ZPlayerData.All().Where( p => !p.IsSpectator ).OrderBy( _ => Game.Random.Float() ).ToList();
		if ( players.Count == 0 ) return;

		bool freeze = IsPlayersFrozen;
		_traitorWords = $"{Game.Random.FromArray( TraitorWordPool )} / {Game.Random.FromArray( TraitorWordPool )}";

		// Clear per-round role/profession/subrole state so traits never leak across mode switches.
		// Money persists ONLY between rounds 1..5 of a Counter-Strike match (TDM resets to $6500 every round).
		bool preserveBuyMoney = ModeId == ZGameModeId.CStrike && _lastSetupMode == ZGameModeId.CStrike && CStrikeRoundIndex > 1;
		foreach ( var pd in players )
		{
			pd.Profession = ZProfession.Civilian;
			pd.TraitorSubRole = ZTraitorSubRole.Standard;
			pd.PlayerClass = ZPlayerClassId.Default;
			pd.SubClass = "";
			pd.IsIncapacitated = false;
			pd.ForgivePromptUntil = 0f;
			pd.ForgiveKarmaAmount = 0f;
			pd.LastDeathCause = "";
			if ( !preserveBuyMoney ) pd.Money = 0;
		}

		switch ( ModeId )
		{
			case ZGameModeId.Homicide:
				SetupHomicide( players, freeze );
				break;
			case ZGameModeId.HomicideFear:
				SetupHomicideFear( players, freeze );
				break;
			case ZGameModeId.TDM:
				SetupTdm( players, freeze );
				break;
			case ZGameModeId.CStrike:
				SetupCStrike( players, freeze );
				break;
			case ZGameModeId.DM:
				SetupDm( players );
				break;
			case ZGameModeId.Riot:
				SetupRiot( players, freeze );
				break;
			case ZGameModeId.GangWars:
				SetupGangWars( players, freeze );
				break;
			case ZGameModeId.CrisisResponse:
				SetupCrisisResponse( players, freeze );
				break;
			case ZGameModeId.Defense:
				SetupDefense( players );
				break;
			case ZGameModeId.HL2DM:
				SetupHl2dm( players, freeze );
				break;
			case ZGameModeId.Pathowogen:
				SetupPathowogen( players );
				break;
			case ZGameModeId.Superfighters:
				SetupSuperfighters( players );
				break;
			case ZGameModeId.ScugArena:
				SetupScugArena( players );
				break;
			case ZGameModeId.Coop:
				SetupCoop( players );
				break;
			case ZGameModeId.Sandbox:
				SetupSandbox( players );
				break;
		}
	}

	private static List<ZPlayerData> PickKarmaWeighted( List<ZPlayerData> pool, int count )
	{
		var picked = new List<ZPlayerData>();
		if ( count <= 0 || pool.Count == 0 ) return picked;

		var shuffled = pool.OrderBy( _ => Game.Random.Float() ).ToList();
		foreach ( var pd in shuffled )
		{
			if ( picked.Count >= count ) break;
			if ( Game.Random.Int( 1, 100 ) <= (int)MathF.Round( Math.Clamp( pd.Karma, 0f, 100f ) ) )
				picked.Add( pd );
		}
		// Fallback pass so we always fill requested role count even with low-karma lobbies
		foreach ( var pd in shuffled )
		{
			if ( picked.Count >= count ) break;
			if ( !picked.Contains( pd ) ) picked.Add( pd );
		}
		return picked;
	}

	private static void ApplyAttachments( ZWeaponItem item, params string[] attIds )
	{
		if ( item is null || attIds is null || attIds.Length == 0 ) return;
		foreach ( var a in attIds )
		{
			if ( !string.IsNullOrWhiteSpace( a ) )
				ZWeaponItem.ApplyAttachmentId( item, a );
		}
	}

	private static bool IsActiveCombatant( ZPlayerData pd )
	{
		if ( !pd.IsValid() || !pd.IsAlive || pd.IsIncapacitated ) return false;
		if ( pd.ActivePlayer.IsValid() && pd.ActivePlayer.Organism is { Handcuffed: true } ) return false;
		return true;
	}

	private Vector3 SafeOffsetPosition( Vector3 origin, Vector3 offset, float radius = 10f )
	{
		var horiz = offset.WithZ( 0f );
		if ( !Scene.IsValid() || horiz.LengthSquared < 0.01f ) return origin + offset;
		var start = origin + Vector3.Up * 32f;
		var tr = Scene.Trace.Ray( start, start + horiz ).Radius( radius )
			.WithoutTags( "player", "ragdoll", "trigger", "effect", "pickup", "projectile" )
			.Run();
		if ( !tr.Hit ) return origin + offset;
		if ( tr.StartedSolid ) return origin + Vector3.Up * offset.z;
		var delta = tr.EndPosition - start;
		float len = delta.Length;
		var backed = len > 6f ? delta.Normal * (len - 4f) : Vector3.Zero;
		return origin + backed.WithZ( offset.z );
	}

	private void SetupHomicide( List<ZPlayerData> players, bool freeze )
	{
		var sub = HomicideSubMode;
		if ( sub == ZHomicideSubMode.Fear )
		{
			SetupHomicideFear( players, freeze );
			return;
		}

		int n = players.Count;
		int scaledTraitors = Math.Max( 1, (int)MathF.Ceiling( n / 9f ) );
		if ( n > 8 && Game.Random.Int( 1, 8 ) == 1 ) scaledTraitors++;
		int baseTraitors = Math.Max( ZConVars.TraitorAmount, scaledTraitors );
		int traitorCount = sub == ZHomicideSubMode.TraitorDuo
			? Math.Min( 2, Math.Max( 1, n - 1 ) )
			: Math.Clamp( baseTraitors, 1, Math.Max( 1, n - 1 ) );
		bool hasGunman = sub != ZHomicideSubMode.GunFreeZone && n >= 2;

		var traitorSet = new HashSet<ZPlayerData>( PickKarmaWeighted( players, traitorCount ) );
		var nonTraitors = players.Where( p => !traitorSet.Contains( p ) ).ToList();
		ZPlayerData gunmanPd = hasGunman ? PickKarmaWeighted( nonTraitors, 1 ).FirstOrDefault() : null;
		var innocents = nonTraitors.Where( p => p != gunmanPd ).ToList();

		// Authentic 5 professions ONLY in Standard/SOE/Hardcore/TraitorDuo (no Builder in SOE; passive-only, no free items!)
		bool allowProfessions = sub is ZHomicideSubMode.Standard or ZHomicideSubMode.StateOfEmergency or ZHomicideSubMode.Hardcore or ZHomicideSubMode.TraitorDuo;
		if ( allowProfessions && innocents.Count > 0 )
		{
			var profWeights = new Dictionary<ZProfession, float>
			{
				[ZProfession.Doctor] = 1f,
				[ZProfession.Huntsman] = 1f,
				[ZProfession.Engineer] = 1f,
				[ZProfession.Cook] = 1f
			};
			if ( sub != ZHomicideSubMode.StateOfEmergency )
				profWeights[ZProfession.Builder] = 1f;

			int profSlots = (int)MathF.Ceiling( innocents.Count / 2f );
			foreach ( var inn in innocents.OrderBy( _ => Game.Random.Float() ).Take( profSlots ) )
			{
				float totalW = profWeights.Values.Sum();
				float roll = Game.Random.Float( 0f, MathF.Max( 0.001f, totalW ) );
				ZProfession chosen = ZProfession.Doctor;
				float acc = 0f;
				foreach ( var kv in profWeights )
				{
					acc += kv.Value;
					if ( roll <= acc ) { chosen = kv.Key; break; }
				}
				inn.Profession = chosen;
				profWeights[chosen] *= 0.5f; // Halving weight per pick (sv_homicide.lua:1535-1578)
			}
		}

		var subRoles = new[] { ZTraitorSubRole.Standard, ZTraitorSubRole.Assassin, ZTraitorSubRole.Bomber, ZTraitorSubRole.Chemist, ZTraitorSubRole.Infiltrator };
		int soeTraitorFreq = Game.Random.Int( 880, 1070 );

		foreach ( var pd in players )
		{
			pd.PlayerClass = ZPlayerClassId.Default;
			pd.TraitorSubRole = ZTraitorSubRole.Standard;
			pd.Money = 0;

			if ( traitorSet.Contains( pd ) )
			{
				pd.Role = ZRole.Traitor;
				pd.Team = ZTeam.Traitor;
				pd.TraitorSubRole = sub is ZHomicideSubMode.WildWest or ZHomicideSubMode.SuicideLunatic
					? ZTraitorSubRole.Standard
					: Game.Random.FromArray( subRoles );
				pd.Money = sub == ZHomicideSubMode.Hardcore ? 0 : 6;
			}
			else if ( pd == gunmanPd )
			{
				pd.Role = sub == ZHomicideSubMode.WildWest ? ZRole.Sheriff : ZRole.Gunman;
				pd.Team = ZTeam.Innocent;
			}
			else
			{
				pd.Role = ZRole.Innocent;
				pd.Team = ZTeam.Innocent;
			}

			var p = SpawnPlayerForData( pd, ZSpawnKind.Player, freeze );
			if ( !p.IsValid() || !p.Inventory.IsValid() || !p.Organism.IsValid() ) continue;
			if ( sub == ZHomicideSubMode.WildWest ) { p.OutfitId = "cls_cowboy"; p.ClothingRevision++; p.RebuildClothing(); }
			if ( pd.Profession == ZProfession.Doctor ) p.Organism.IsDoctor = true;

			if ( pd.Role == ZRole.Traitor )
			{
				GiveHomicideTraitorKit( p, pd, sub, soeTraitorFreq );
				SendRoleIntro( p, pd, _traitorWords );
			}
			else if ( pd.Role is ZRole.Gunman or ZRole.Sheriff )
			{
				if ( sub == ZHomicideSubMode.WildWest )
				{
					// Exact sv_homicide.lua:403-406: Sheriff gets Winchester + .357 with 0 extra mags
					p.Inventory.HasSling = true;
					p.Inventory.Give( "weapon_winchester", 0 );
					p.Inventory.Give( "weapon_revolver357", 0 );
					p.Inventory.Give( "weapon_handcuffs", 0 );
					p.Inventory.Give( "weapon_handcuffs_key", 0 );
				}
				else if ( sub == ZHomicideSubMode.StateOfEmergency )
				{
					// Exact sv_homicide.lua:574-578: SOE Gunman gets Remington 870 or Kar98 with 0 extra mags
					p.Inventory.HasSling = true;
					if ( Game.Random.Int( 0, 1 ) == 0 )
					{
						p.Inventory.Give( "weapon_remington870", 0 );
					}
					else
					{
						var k98 = p.Inventory.Give( "weapon_kar98", 0 );
						ApplyAttachments( k98, "optic12" );
						p.Inventory.PushSync();
					}
				}
				else
				{
					// Standard/Hardcore/TraitorDuo Gunman: PX4 with 0 extra mags (sv_homicide.lua:288)
					p.Inventory.Give( "weapon_px4beretta", 0 );
				}
				if ( sub != ZHomicideSubMode.Hardcore ) p.Inventory.Give( "weapon_bandage_sh", 0 );
				SendRoleIntro( p, pd );
			}
			else
			{
				if ( sub == ZHomicideSubMode.WildWest )
				{
					// Exact sv_homicide.lua:415-416: WildWest bystanders get loaded gun with 0 extra mags (bNoAmmo = true)
					p.Inventory.HasSling = true;
					p.Inventory.Give( Game.Random.FromArray( WildWestBystanderGuns ), 0 );
				}
				else if ( sub != ZHomicideSubMode.Hardcore )
				{
					// Passive professions receive NO free items (sh_homicide.lua:271)
					p.Inventory.Give( "weapon_bandage_sh", 0 );
				}
				if ( !pd.IsBot )
				{
					SendRoleIntro( p, pd );
					if ( sub == ZHomicideSubMode.Hardcore )
						p.ChatNotice( "HARDCORE HOMICIDE — No crutches, trust no one.", ZNotifyTone.Danger, silent: false );
				}
			}
		}

		// Spawn iconic Homicide decoy murder victim corpse
		var decoyPos = PickSpawnTransform( ZSpawnKind.LootAny ).Position;
		ZCorpse.SpawnDecoyCorpse( Scene, decoyPos, sub == ZHomicideSubMode.WildWest );
	}

	private static void GiveHomicideTraitorKit( ZPlayer p, ZPlayerData pd, ZHomicideSubMode sub, int soeTraitorFreq )
	{
		p.Organism.StaminaRange = pd.TraitorSubRole == ZTraitorSubRole.Assassin ? 300f : 220f;
		p.Organism.Stamina = p.Organism.StaminaRange;
		p.Inventory.HasFlashlight = true;

		if ( sub == ZHomicideSubMode.WildWest )
		{
			p.Inventory.HasSling = true;
			p.Inventory.Give( "weapon_sogknife", 0 );
			p.Inventory.Give( "weapon_hg_type59_tpik", 0 );
			p.Inventory.Give( "weapon_adrenaline", 0 );
			p.Inventory.Give( Game.Random.Int( 0, 1 ) == 0 ? "weapon_winchester" : "weapon_revolver2", 1 );
			p.Inventory.Give( "weapon_traitor_ied", 0 );
			p.Inventory.Give( "weapon_hg_molotov_tpik", 0 );
			p.Inventory.Give( "weapon_hg_smokenade_tpik", 0 );
			return;
		}

		if ( sub == ZHomicideSubMode.SuicideLunatic )
		{
			p.Inventory.Give( "weapon_sogknife", 0 );
			p.Inventory.Give( "weapon_hg_type59_tpik", 0 );
			p.Inventory.Give( "weapon_hg_type59_tpik", 0 );
			p.Inventory.Give( "weapon_hg_molotov_tpik", 0 );
			p.Inventory.Give( "weapon_traitor_ied", 0 );
			p.Inventory.Give( "weapon_adrenaline", 0 );
			return;
		}

		bool isSoe = sub == ZHomicideSubMode.StateOfEmergency;
		if ( isSoe )
		{
			pd.SetRadioChannel( soeTraitorFreq );
			p.Inventory.Give( "weapon_walkie_talkie", 0 );
			if ( !pd.IsBot )
				p.ChatNotice( $"Traitor Radio Frequency: {soeTraitorFreq / 10f:F1} MHz", ZNotifyTone.Traitor, silent: false );
		}

		switch ( pd.TraitorSubRole )
		{
			case ZTraitorSubRole.Infiltrator:
				p.Inventory.Give( "weapon_sogknife", 0 );
				p.Inventory.Give( "weapon_adrenaline", 0 );
				p.Inventory.Give( "weapon_hg_smokenade_tpik", 0 );
				if ( isSoe ) p.Inventory.Give( "weapon_taser", 2 );
				break;

			case ZTraitorSubRole.Assassin:
				p.Organism.RecoilMul = isSoe ? 0.4f : 0.8f;
				p.Inventory.Give( isSoe ? "weapon_sogknife" : "weapon_buck200knife", 0 );
				p.Inventory.Give( "weapon_adrenaline", 0 );
				if ( !isSoe )
				{
					p.Inventory.Give( "weapon_hg_shuriken", 0 );
					p.Inventory.Give( "weapon_hg_smokenade_tpik", 0 );
				}
				break;

			case ZTraitorSubRole.Chemist:
				p.Inventory.Give( "weapon_sogknife", 0 );
				p.Inventory.Give( "weapon_adrenaline", 0 );
				p.Inventory.Give( "weapon_traitor_poison1", 0 );
				p.Inventory.Give( "weapon_traitor_poison2", 0 );
				p.Inventory.Give( "weapon_traitor_poison3", 0 );
				p.Inventory.Give( "weapon_traitor_poison4", 0 );
				p.Inventory.Give( "weapon_traitor_poison_consumable", 0 );
				break;

			default: // Standard & Bomber
				if ( isSoe )
				{
					// Exact sv_homicide.lua:555-556: suppressed P22 with 0 extra mags
					var p22 = p.Inventory.Give( "weapon_p22", 0 );
					if ( p22 is not null ) p22.Suppressed = true;
					p.Inventory.Give( "weapon_sogknife", 0 );
					p.Inventory.Give( "weapon_hg_rgd_tpik", 0 );
					p.Inventory.Give( "weapon_adrenaline", 0 );
					p.Inventory.Give( "weapon_hg_smokenade_tpik", 0 );
					p.Inventory.Give( "weapon_traitor_ied", 0 );
					p.Inventory.Give( "weapon_traitor_poison2", 0 );
					p.Inventory.Give( "weapon_traitor_poison3", 0 );
					if ( pd.TraitorSubRole == ZTraitorSubRole.Bomber )
						p.Inventory.Give( "weapon_claymore", 0 );
					p.Inventory.PushSync();
				}
				else
				{
					// Exact sv_homicide.lua:278,491 & sh_homicide.lua:32: Zoraki with 0 extra mags
					p.Inventory.Give( "weapon_zoraki", 0 );
					p.Inventory.Give( "weapon_buck200knife", 0 );
					p.Inventory.Give( Game.Random.Int( 0, 1 ) == 0 ? "weapon_hg_rgd_tpik" : "weapon_hg_type59_tpik", 0 );
					p.Inventory.Give( "weapon_adrenaline", 0 );
					p.Inventory.Give( "weapon_hg_shuriken", 0 );
					p.Inventory.Give( "weapon_hg_smokenade_tpik", 0 );
					p.Inventory.Give( "weapon_traitor_ied", 0 );
					p.Inventory.Give( "weapon_traitor_poison1", 0 );
					p.Inventory.Give( "weapon_traitor_suit", 0 );
					p.Inventory.Give( "weapon_hg_jam", 0 );
					if ( pd.TraitorSubRole == ZTraitorSubRole.Bomber )
						p.Inventory.Give( "weapon_claymore", 0 );
				}
				break;
		}
	}

	private void SetupHomicideFear( List<ZPlayerData> players, bool freeze )
	{
		// Authentic homicide_fear spawns 0 player stalkers (sv_fear.lua:136) — all players are hunted by the AI Horror Director
		foreach ( var pd in players )
		{
			pd.PlayerClass = ZPlayerClassId.Default;
			pd.Role = ZRole.Innocent;
			pd.Team = ZTeam.Innocent;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player, freeze );
			if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
			p.Inventory.HasFlashlight = true;
			p.Inventory.Give( "weapon_bandage_sh", 0 );
			p.FlashlightOn = true;
			if ( !pd.IsBot )
			{
				SendRoleIntro( p, pd );
				p.Notify( "Don't look directly at it. Survive until dawn.", ZNotifyTone.Danger, 6f );
			}
		}
		_nextFearEvent = Time.Now + 18f;
		_nextFearStuffTick = Time.Now + 6f;
	}

	private static void SplitBalancedTwoTeams( List<ZPlayerData> players, out List<ZPlayerData> teamA, out List<ZPlayerData> teamB )
	{
		teamA = new List<ZPlayerData>();
		teamB = new List<ZPlayerData>();
		if ( players is null || players.Count == 0 ) return;

		var humans = new List<ZPlayerData>();
		var bots = new List<ZPlayerData>();
		for ( int i = 0; i < players.Count; i++ )
		{
			if ( players[i].IsBot ) bots.Add( players[i] );
			else humans.Add( players[i] );
		}

		// Randomize which side receives the odd player; split humans evenly first, then balance totals with bots
		bool putA = Game.Random.Int( 0, 1 ) == 0;
		for ( int i = 0; i < humans.Count; i++ )
		{
			if ( putA ) teamA.Add( humans[i] );
			else teamB.Add( humans[i] );
			putA = !putA;
		}

		int humansA = teamA.Count;
		int humansB = teamB.Count;
		for ( int i = 0; i < bots.Count; i++ )
		{
			bool pickA;
			if ( teamA.Count != teamB.Count )
				pickA = teamA.Count < teamB.Count;
			else if ( humansA != humansB )
				pickA = humansA < humansB;
			else
				pickA = Game.Random.Int( 0, 1 ) == 0;

			if ( pickA ) teamA.Add( bots[i] );
			else teamB.Add( bots[i] );
		}
	}

	private static void SplitBalancedRatio( List<ZPlayerData> players, int targetA, out List<ZPlayerData> teamA, out List<ZPlayerData> teamB )
	{
		teamA = new List<ZPlayerData>();
		teamB = new List<ZPlayerData>();
		if ( players is null || players.Count == 0 ) return;

		int n = players.Count;
		targetA = Math.Clamp( targetA, 0, n );
		int targetB = n - targetA;

		var humans = new List<ZPlayerData>();
		var bots = new List<ZPlayerData>();
		for ( int i = 0; i < n; i++ )
		{
			if ( players[i].IsBot ) bots.Add( players[i] );
			else humans.Add( players[i] );
		}

		// Distribute humans proportionally across both sides so humans never clump vs all bots
		int humansA = humans.Count > 0 ? (int)MathF.Round( humans.Count * ((float)targetA / n) ) : 0;
		if ( humans.Count >= 2 && targetA >= 1 && targetB >= 1 )
			humansA = Math.Clamp( humansA, 1, Math.Min( targetA, humans.Count - 1 ) );
		else
			humansA = Math.Clamp( humansA, 0, Math.Min( targetA, humans.Count ) );

		for ( int i = 0; i < humans.Count; i++ )
		{
			if ( i < humansA ) teamA.Add( humans[i] );
			else teamB.Add( humans[i] );
		}

		for ( int i = 0; i < bots.Count; i++ )
		{
			if ( teamA.Count < targetA ) teamA.Add( bots[i] );
			else teamB.Add( bots[i] );
		}

		while ( teamA.Count < targetA && teamB.Count > 0 )
		{
			var moved = teamB[^1];
			teamB.RemoveAt( teamB.Count - 1 );
			teamA.Add( moved );
		}
		while ( teamA.Count > targetA && teamA.Count > 0 )
		{
			var moved = teamA[^1];
			teamA.RemoveAt( teamA.Count - 1 );
			teamB.Add( moved );
		}
	}

	private void BalanceCStrikeTeams( List<ZPlayerData> players, bool freshMatch, out List<ZPlayerData> teamT, out List<ZPlayerData> teamCT )
	{
		if ( freshMatch )
		{
			SplitBalancedTwoTeams( players, out teamT, out teamCT );
			return;
		}

		var listT = new List<ZPlayerData>();
		var listCT = new List<ZPlayerData>();
		var unassignedHumans = new List<ZPlayerData>();
		var unassignedBots = new List<ZPlayerData>();

		for ( int i = 0; i < players.Count; i++ )
		{
			var pd = players[i];
			if ( pd.Team == ZTeam.Terrorist ) listT.Add( pd );
			else if ( pd.Team == ZTeam.Police ) listCT.Add( pd );
			else if ( pd.IsBot ) unassignedBots.Add( pd );
			else unassignedHumans.Add( pd );
		}

		void PlaceUnassigned( List<ZPlayerData> list )
		{
			for ( int i = 0; i < list.Count; i++ )
			{
				var pd = list[i];
				int hT = listT.Count( x => !x.IsBot );
				int hCT = listCT.Count( x => !x.IsBot );
				bool pickT;
				if ( listT.Count != listCT.Count )
					pickT = listT.Count < listCT.Count;
				else if ( !pd.IsBot && hT != hCT )
					pickT = hT < hCT;
				else
					pickT = Game.Random.Int( 0, 1 ) == 0;

				if ( pickT ) listT.Add( pd );
				else listCT.Add( pd );
			}
		}

		PlaceUnassigned( unassignedHumans );
		PlaceUnassigned( unassignedBots );

		// Rebalance headcount when disconnects/spectators skew teams by >= 2 (prefer bots, then non-carryover humans)
		ZPlayerData PickRebalanceCandidate( List<ZPlayerData> fromTeam, bool preferHuman )
		{
			if ( !preferHuman )
			{
				var botNoCarry = fromTeam.FirstOrDefault( x => x.IsBot && !_cstrikeCarryover.ContainsKey( x.GameObject.Id ) );
				if ( botNoCarry.IsValid() ) return botNoCarry;
				var anyBot = fromTeam.FirstOrDefault( x => x.IsBot );
				if ( anyBot.IsValid() ) return anyBot;
			}
			var humanNoCarry = fromTeam.FirstOrDefault( x => !x.IsBot && !_cstrikeCarryover.ContainsKey( x.GameObject.Id ) );
			if ( humanNoCarry.IsValid() ) return humanNoCarry;
			var anyHuman = fromTeam.FirstOrDefault( x => !x.IsBot );
			return anyHuman.IsValid() ? anyHuman : fromTeam[^1];
		}

		while ( Math.Abs( listT.Count - listCT.Count ) > 1 )
		{
			bool fromT = listT.Count > listCT.Count;
			var src = fromT ? listT : listCT;
			var dst = fromT ? listCT : listT;
			int hSrc = src.Count( x => !x.IsBot );
			int hDst = dst.Count( x => !x.IsBot );
			bool preferHuman = hSrc > hDst + 1;
			var moved = PickRebalanceCandidate( src, preferHuman );
			src.Remove( moved );
			dst.Add( moved );
		}

		// If totals are balanced but humans are skewed by >= 2 and smaller-human side has a bot, swap 1 human with 1 bot
		for ( int guard = 0; guard < players.Count; guard++ )
		{
			int hT = listT.Count( x => !x.IsBot );
			int hCT = listCT.Count( x => !x.IsBot );
			if ( Math.Abs( hT - hCT ) < 2 ) break;
			var src = hT > hCT ? listT : listCT;
			var dst = hT > hCT ? listCT : listT;
			var botSwap = dst.FirstOrDefault( x => x.IsBot && !_cstrikeCarryover.ContainsKey( x.GameObject.Id ) )
				?? dst.FirstOrDefault( x => x.IsBot );
			if ( !botSwap.IsValid() ) break;
			var humanSwap = src.FirstOrDefault( x => !x.IsBot && !_cstrikeCarryover.ContainsKey( x.GameObject.Id ) )
				?? src.FirstOrDefault( x => !x.IsBot );
			if ( !humanSwap.IsValid() ) break;
			src.Remove( humanSwap );
			dst.Remove( botSwap );
			dst.Add( humanSwap );
			src.Add( botSwap );
		}

		teamT = listT;
		teamCT = listCT;
	}

	private void SetupTdm( List<ZPlayerData> players, bool freeze )
	{
		// Exact sv_tdm.lua: reset $6500 every round + minimal starter kit (no free AKM/M4A1 or class armor!)
		int ctFreq = Game.Random.Int( 880, 950 );
		int tFreq = Game.Random.Int( 1000, 1080 );
		SplitBalancedTwoTeams( players, out var teamTList, out var teamCtList );

		void SpawnTdmSide( List<ZPlayerData> side, bool teamT )
		{
			for ( int i = 0; i < side.Count; i++ )
			{
				var pd = side[i];
				pd.Role = teamT ? ZRole.Terrorist : ZRole.SWAT;
				pd.Team = teamT ? ZTeam.Terrorist : ZTeam.Police;
				pd.PlayerClass = teamT ? ZPlayerClassId.Terrorist : ZPlayerClassId.SWAT;
				pd.Money = 6500;
				pd.SetRadioChannel( teamT ? tFreq : ctFreq );

				var p = SpawnPlayerForData( pd, teamT ? ZSpawnKind.TeamA : ZSpawnKind.TeamB, freeze );
				if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
				p.Armor?.ClearAll();
				p.Inventory.HasSling = true;
				p.Inventory.HasFlashlight = true;
				p.Inventory.Give( "weapon_melee", 0 );
				p.Inventory.Give( "weapon_bandage_sh", 0 );
				p.Inventory.Give( "weapon_tourniquet", 0 );
				p.Inventory.Give( "weapon_walkie_talkie", 0 );
				p.Inventory.SelectSlot( 0 );
				if ( pd.IsBot )
					AutoBuyBotLoadout( p, pd, teamT );
				else
				{
					SendRoleIntro( p, pd );
					p.ChatNotice( $"Press [B] or [O] to open Buy Menu! Team Radio: {(teamT ? tFreq : ctFreq) / 10f:F1} MHz", ZNotifyTone.Info );
				}
			}
		}

		SpawnTdmSide( teamTList, true );
		SpawnTdmSide( teamCtList, false );
	}

	private void SetupCStrike( List<ZPlayerData> players, bool freeze )
	{
		int ctFreq = Game.Random.Int( 880, 950 );
		int tFreq = Game.Random.Int( 1000, 1080 );
		bool freshMatch = CStrikeRoundIndex <= 1;
		BalanceCStrikeTeams( players, freshMatch, out var teamTList, out var teamCtList );

		void SpawnCStrikeSide( List<ZPlayerData> side, bool teamT )
		{
			for ( int i = 0; i < side.Count; i++ )
			{
				var pd = side[i];
				pd.Role = teamT ? ZRole.Terrorist : ZRole.SWAT;
				pd.Team = teamT ? ZTeam.Terrorist : ZTeam.Police;
				pd.PlayerClass = teamT ? ZPlayerClassId.Terrorist : ZPlayerClassId.SWAT;

				if ( freshMatch ) pd.Money = 1000;
				else pd.Money = Math.Clamp( pd.Money, 0, 16000 );
				pd.SetRadioChannel( teamT ? tFreq : ctFreq );

				var p = SpawnPlayerForData( pd, teamT ? ZSpawnKind.TeamA : ZSpawnKind.TeamB, freeze );
				if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
				p.Armor?.ClearAll();

				if ( !freshMatch && _cstrikeCarryover.TryGetValue( pd.GameObject.Id, out var carry ) && carry is not null )
				{
					p.Inventory.HasSling = carry.HasSling;
					p.Inventory.HasFlashlight = carry.HasFlashlight;
					foreach ( var it in carry.Items )
						p.Inventory.Give( it.WeaponId, 0, customItem: it );
					foreach ( var kv in carry.Ammo )
						p.Inventory.AddAmmo( kv.Key, kv.Value );
					if ( p.Armor.IsValid() )
					{
						foreach ( var (aid, adur) in carry.Armors )
							p.Armor.Equip( aid, adur );
					}
					SelectBestSpawnSlot( p.Inventory );
				}
				else
				{
					p.Inventory.HasSling = true;
					p.Inventory.HasFlashlight = true;
					p.Inventory.Give( "weapon_melee", 0 );
					p.Inventory.Give( "weapon_bandage_sh", 0 );
					p.Inventory.Give( "weapon_tourniquet", 0 );
					p.Inventory.Give( "weapon_walkie_talkie", 0 );
					p.Inventory.SelectSlot( 0 );
				}

				if ( pd.IsBot )
				{
					AutoBuyBotLoadout( p, pd, teamT );
				}
				else
				{
					SendRoleIntro( p, pd );
					p.ChatNotice( $"Round {Math.Max( 1, CStrikeRoundIndex )}/5 · Press [B] or [O] to open Buy Menu! Radio: {(teamT ? tFreq : ctFreq) / 10f:F1} MHz", ZNotifyTone.Info );
				}
			}
		}

		SpawnCStrikeSide( teamTList, true );
		SpawnCStrikeSide( teamCtList, false );

		// Spawn C4 at Terrorist spawn farthest from BombSiteA/BombSiteB (sv_cstrike.lua)
		var activeSpawns = Scene.GetAllComponents<ZSpawnPoint>().Where( s => s.IsValid() && s.Active ).ToList();
		var tSpawns = activeSpawns.Where( s => s.Kind == ZSpawnKind.TeamA ).ToList();
		var bombSites = activeSpawns.Where( s => s.Kind is ZSpawnKind.BombSiteA or ZSpawnKind.BombSiteB ).ToList();
		Vector3 bombOrigin;
		if ( tSpawns.Count > 0 && bombSites.Count > 0 )
		{
			var bestT = tSpawns.OrderByDescending( ts => bombSites.Min( bs => bs.WorldPosition.Distance( ts.WorldPosition ) ) ).First();
			bombOrigin = bestT.WorldPosition + Vector3.Up * 4f;
		}
		else
		{
			bombOrigin = PickSpawnTransform( ZSpawnKind.TeamA ).Position;
		}
		var bombPos = SafeOffsetPosition( bombOrigin, Vector3.Forward * 36f, 8f );
		ZBombEntity.Spawn( Scene, bombPos );
	}

	private static void AutoBuyBotLoadout( ZPlayer p, ZPlayerData pd, bool isT )
	{
		if ( !pd.IsValid() || !pd.IsBot || !p.IsValid() || !p.Inventory.IsValid() ) return;

		bool TryBotBuy( string entryId )
		{
			var entry = ZShopDatabase.Entries.FirstOrDefault( e => e.Id == entryId && !e.TraitorOnly );
			if ( entry is null || pd.Money < entry.Price ) return false;
			if ( entry.TeamFilter.HasValue && pd.Team != entry.TeamFilter.Value ) return false;
			if ( entry.Kind == "weapon" )
			{
				if ( p.Inventory.HasWeapon( entry.Id ) ) return false;
				var wi = p.Inventory.Give( entry.Id, 1 );
				if ( wi is null ) return false;
			}
			else if ( entry.Kind == "armor" )
			{
				if ( !p.Armor.IsValid() || !p.Armor.Equip( entry.Id, dropExisting: false ) ) return false;
			}
			else
			{
				return false;
			}
			pd.Money -= entry.Price;
			return true;
		}

		bool TryBuyRandomFrom( params string[] ids )
		{
			foreach ( var id in ids.OrderBy( _ => Game.Random.Float() ) )
			{
				if ( TryBotBuy( id ) ) return true;
			}
			return false;
		}

		bool hasPrimary = p.Inventory.Items.Any( it => it is not null && ZWeaponDatabase.Get( it.WeaponId ) is { IsFirearm: true, Slot: 1 } );
		bool hasSecondary = p.Inventory.Items.Any( it => it is not null && ZWeaponDatabase.Get( it.WeaponId ) is { IsFirearm: true, Slot: 2 } );

		if ( !hasPrimary )
		{
			string[] rifles = isT
				? [ "weapon_akm", "weapon_ak74", "weapon_sks", "weapon_sg552", "weapon_ak74u" ]
				: [ "weapon_hk416", "weapon_m4a1", "weapon_sg552", "weapon_mini14" ];
			string[] smgs = isT
				? [ "weapon_mac11", "weapon_uzi", "weapon_skorpion", "weapon_mp5" ]
				: [ "weapon_p90", "weapon_vector", "weapon_mp7", "weapon_mp5" ];
			if ( !TryBuyRandomFrom( rifles ) )
				TryBuyRandomFrom( smgs );
		}

		if ( !hasSecondary )
		{
			string[] pistols = isT
				? [ "weapon_deagle", "weapon_glock17", "weapon_hk_usp", "weapon_makarov" ]
				: [ "weapon_glock17", "weapon_m9beretta", "weapon_hk_usp", "weapon_cz75" ];
			TryBuyRandomFrom( pistols );
		}

		if ( p.Armor.IsValid() )
		{
			bool needTorso = string.IsNullOrEmpty( p.Armor.TorsoId )
				|| p.Armor.Torso is null
				|| p.Armor.TorsoDur < p.Armor.Torso.DurabilityMax * 0.55f;
			if ( needTorso )
			{
				if ( !TryBotBuy( "vest4" ) )
					TryBotBuy( "vest3" );
			}
			bool needHead = string.IsNullOrEmpty( p.Armor.HeadId )
				|| p.Armor.Head is null
				|| p.Armor.HeadDur < p.Armor.Head.DurabilityMax * 0.55f;
			if ( needHead )
			{
				string teamHelm = isT ? "helmet6" : "helmet3";
				if ( !TryBotBuy( teamHelm ) )
					TryBotBuy( "helmet1" );
			}
		}

		// Top up reserve ammo for ALL owned firearms (including carried-over CStrike guns!)
		for ( int i = 0; i < p.Inventory.Items.Count; i++ )
		{
			var item = p.Inventory.Items[i];
			if ( item is null ) continue;
			var def = ZWeaponDatabase.Get( item.WeaponId );
			if ( def is not { IsFirearm: true } ) continue;
			var ammoEntry = ZShopDatabase.FindAmmoEntryForWeapon( item.WeaponId );
			if ( ammoEntry is null || ammoEntry.Amount <= 0 ) continue;
			int targetReserve = def.Slot == 1
				? Math.Max( def.ClipSize * 3, 45 )
				: Math.Max( def.ClipSize * 2, 24 );
			for ( int buys = 0; buys < 6 && p.Inventory.GetAmmo( ammoEntry.Id ) < targetReserve && pd.Money >= ammoEntry.Price; buys++ )
			{
				pd.Money -= ammoEntry.Price;
				p.Inventory.AddAmmo( ammoEntry.Id, ammoEntry.Amount );
			}
		}

		// Mount up to 2 compatible attachments on primary firearm (1 sight/holo + 1 barrel/suppressor or grip), keeping $200 reserve
		int primaryIdx = -1;
		ZShopEntry primaryShopEntry = null;
		for ( int i = 0; i < p.Inventory.Items.Count; i++ )
		{
			var item = p.Inventory.Items[i];
			if ( item is null ) continue;
			var def = ZWeaponDatabase.Get( item.WeaponId );
			if ( def is not { IsFirearm: true, Slot: 1 } ) continue;
			var se = ZShopDatabase.Entries.FirstOrDefault( e => e.Kind == "weapon" && !e.TraitorOnly && string.Equals( e.Id, item.WeaponId, StringComparison.OrdinalIgnoreCase ) );
			if ( se is null ) continue;
			primaryIdx = i;
			primaryShopEntry = se;
			break;
		}
		if ( primaryIdx >= 0 && primaryShopEntry is not null )
		{
			var compatAtts = ZShopDatabase.GetAttachmentsForWeapon( primaryShopEntry );
			bool gotSight = !string.IsNullOrEmpty( p.Inventory.Items[primaryIdx].OpticId );
			bool gotSecond = !string.IsNullOrEmpty( p.Inventory.Items[primaryIdx].BarrelId ) || !string.IsNullOrEmpty( p.Inventory.Items[primaryIdx].GripId );
			int mounted = 0;
			foreach ( var attId in compatAtts )
			{
				if ( mounted >= 2 || (gotSight && gotSecond) ) break;
				if ( !ZInventory.IsAttachmentCompatible( primaryShopEntry.Id, attId, out string slot ) ) continue;
				string sl = (slot ?? "").ToLowerInvariant();
				bool isSight = sl == "sight";
				bool isBarrelOrGrip = sl is "barrel" or "grip";
				if ( isSight && gotSight ) continue;
				if ( isBarrelOrGrip && gotSecond ) continue;
				if ( !isSight && !isBarrelOrGrip ) continue;

				int attPrice = ZShopDatabase.GetAttachmentPrice( attId );
				if ( pd.Money < attPrice + 200 ) continue;
				if ( p.Inventory.MountAttachment( attId, primaryIdx, bypassSandboxGate: true ) )
				{
					pd.Money -= attPrice;
					mounted++;
					if ( isSight ) gotSight = true;
					else if ( isBarrelOrGrip ) gotSecond = true;
				}
			}
		}

		// Useful leftover medicine instead of unused grenades
		if ( !p.Inventory.HasWeapon( "weapon_medkit_sh" ) && pd.Money >= 650 )
			TryBotBuy( "weapon_medkit_sh" );
		if ( !p.Inventory.HasWeapon( "weapon_painkillers" ) && pd.Money >= 200 )
			TryBotBuy( "weapon_painkillers" );

		p.Inventory.PushSync();
		SelectBestSpawnSlot( p.Inventory );
	}

	private static void SelectBestSpawnSlot( ZInventory inv )
	{
		if ( !inv.IsValid() ) return;
		inv.SelectSlot( 1 );
		if ( inv.ActiveIndex == 0 ) inv.SelectSlot( 2 );
	}

	private void SetupDm( List<ZPlayerData> players )
	{
		var loadout = Game.Random.FromArray( DmLoadouts );
		_dmSharedGun = loadout.Primary;

		foreach ( var pd in players )
		{
			pd.Role = ZRole.Fighter;
			pd.Team = ZTeam.Neutral;
			pd.PlayerClass = ZPlayerClassId.Default;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
			if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
			if ( p.Organism.IsValid() ) p.Organism.RecoilMul = 0.5f;
			p.Inventory.HasSling = true;
			p.Inventory.HasFlashlight = true;

			var primary = p.Inventory.Give( loadout.Primary, loadout.AmmoMags, equip: true );
			ApplyAttachments( primary, loadout.Atts );
			if ( !string.IsNullOrEmpty( loadout.Secondary ) )
				p.Inventory.Give( loadout.Secondary, loadout.Ammo2Mags );

			if ( p.Armor.IsValid() )
			{
				foreach ( var a in loadout.Armor ) p.Armor.Equip( a );
			}
			p.Inventory.Give( loadout.Melee ?? Game.Random.FromArray( DmMelees ), 0 );
			if ( !loadout.NoGrenade )
			{
				int gCount = Game.Random.Int( 1, 2 );
				for ( int g = 0; g < gCount; g++ )
					p.Inventory.Give( Game.Random.FromArray( DmGrenades ), 0 );
			}
			p.Inventory.Give( "weapon_bandage_sh", 0 );
			p.Inventory.Give( "weapon_tourniquet", 0 );
			p.Inventory.Give( "weapon_walkie_talkie", 0 );
			p.Inventory.PushSync();

			SendRoleIntro( p, pd );
		}
	}

	private void SetupRiot( List<ZPlayerData> players, bool freeze )
	{
		// Balanced Law Enforcement vs Rioters split (no ballistic shield; proportional humans across both sides)
		int lawCount = players.Count <= 1 ? players.Count : Math.Clamp( players.Count / 2, 1, players.Count - 1 );
		SplitBalancedRatio( players, lawCount, out var lawTeam, out var riotTeam );

		for ( int i = 0; i < lawTeam.Count; i++ )
		{
			var pd = lawTeam[i];
			pd.Role = ZRole.Police;
			pd.Team = ZTeam.Police;
			pd.PlayerClass = ZPlayerClassId.Police;
			var p = SpawnPlayerForData( pd, ZSpawnKind.RiotLaw, freeze, fallbackKind: ZSpawnKind.TeamB );
			if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
			p.Armor?.ClearAll();
			if ( p.Armor.IsValid() ) { p.Armor.Equip( "helmet3" ); p.Armor.Equip( "vest2" ); }
			p.Inventory.HasSling = true;
			p.Inventory.HasFlashlight = true;
			p.Inventory.Give( "weapon_hg_tonfa", 0, equip: true );
			p.Inventory.Give( "weapon_taser", 0 );
			p.Inventory.Give( "weapon_handcuffs", 0 );
			p.Inventory.Give( "weapon_handcuffs_key", 0 );
			p.Inventory.Give( "weapon_walkie_talkie", 0 );
			if ( i == 0 )
				p.Inventory.Give( "weapon_ram", 0 );
			else if ( i == 1 )
				p.Inventory.Give( "weapon_remington870", 0 );
			SendRoleIntro( p, pd );
		}

		for ( int riotIdx = 0; riotIdx < riotTeam.Count; riotIdx++ )
		{
			var pd = riotTeam[riotIdx];
			pd.Role = ZRole.Rioter;
			pd.Team = ZTeam.Rioter;
			pd.PlayerClass = ZPlayerClassId.Terrorist;
			var p = SpawnPlayerForData( pd, ZSpawnKind.RiotRioter, freeze, fallbackKind: ZSpawnKind.TeamA );
			if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
			p.Armor?.ClearAll();
			if ( Game.Random.Float() < 0.4f && p.Armor.IsValid() ) p.Armor.Equip( "helmet2" );
			p.Inventory.Give( Game.Random.FromArray( RiotMelees ), 0, equip: true );
			p.Inventory.Give( Game.Random.FromArray( RiotConsumables ), 0 );
			if ( riotIdx == 0 ) p.Inventory.Give( "weapon_hg_molotov_tpik", 0 );
			else if ( riotIdx == 1 ) p.Inventory.Give( "weapon_mp-80", 0 );
			SendRoleIntro( p, pd );
		}
	}

	private void SetupGangWars( List<ZPlayerData> players, bool freeze )
	{
		SplitBalancedTwoTeams( players, out var bloodzList, out var grooveList );

		void SpawnGangSide( List<ZPlayerData> side, bool bloodz )
		{
			for ( int i = 0; i < side.Count; i++ )
			{
				var pd = side[i];
				pd.Role = bloodz ? ZRole.Bloodz : ZRole.Groove;
				pd.Team = bloodz ? ZTeam.Bloodz : ZTeam.Groove;
				pd.PlayerClass = bloodz ? ZPlayerClassId.Bloodz : ZPlayerClassId.Groove;
				var p = SpawnPlayerForData( pd, bloodz ? ZSpawnKind.GangBloodz : ZSpawnKind.GangGroove, freeze, fallbackKind: bloodz ? ZSpawnKind.TeamA : ZSpawnKind.TeamB );
				if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
				p.Inventory.Give( Game.Random.FromArray( GangWarsWeapons ), 3, equip: true );
				p.Inventory.Give( "weapon_bandage_sh", 0 );
				p.Inventory.Give( "weapon_tourniquet", 0 );
				p.Inventory.Give( "weapon_fentanyl", 0 );
				SendRoleIntro( p, pd );
			}
		}

		SpawnGangSide( bloodzList, true );
		SpawnGangSide( grooveList, false );
	}

	private void SetupHl2dm( List<ZPlayerData> players, bool freeze )
	{
		int n = players.Count;
		int elites = 1, shotgunners = 1, snipersC = n > 6 ? 1 : 0;
		int medics = 1, grenadiers = n > 6 ? 1 : 0, snipersR = n > 6 ? 1 : 0;
		SplitBalancedTwoTeams( players, out var rebelList, out var combineList );

		void SpawnHl2Side( List<ZPlayerData> side, bool rebel )
		{
			for ( int i = 0; i < side.Count; i++ )
			{
				var pd = side[i];
				pd.Role = rebel ? ZRole.Rebel : ZRole.Combine;
				pd.Team = rebel ? ZTeam.Rebel : ZTeam.Combine;
				pd.PlayerClass = rebel ? ZPlayerClassId.Rebel : ZPlayerClassId.Combine;

				string subClass = "";
				if ( !rebel )
				{
					if ( elites > 0 ) { elites--; subClass = "elite"; }
					else if ( shotgunners > 0 ) { shotgunners--; subClass = "shotgunner"; }
					else if ( snipersC > 0 ) { snipersC--; subClass = "sniper"; }
				}
				else
				{
					if ( medics > 0 ) { medics--; subClass = "medic"; pd.Profession = ZProfession.Medic; }
					else if ( grenadiers > 0 ) { grenadiers--; subClass = "grenadier"; pd.Role = ZRole.Grenadier; }
					else if ( snipersR > 0 ) { snipersR--; subClass = "sniper"; }
				}
				if ( !string.IsNullOrEmpty( subClass ) )
				{
					_playerSubClasses[pd.GameObject.Id] = subClass;
					pd.SubClass = subClass;
				}

				var p = SpawnPlayerForData( pd, rebel ? ZSpawnKind.Hl2Rebel : ZSpawnKind.Hl2Combine, freeze, fallbackKind: rebel ? ZSpawnKind.TeamA : ZSpawnKind.TeamB );
				if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
				p.Inventory.HasSling = true;
				p.Inventory.HasFlashlight = true;

				if ( !rebel )
				{
					if ( subClass == "elite" )
					{
						p.Inventory.Give( "weapon_osipr", 3, equip: true );
						p.Inventory.Give( "weapon_hk_usp", 3 );
						p.Inventory.Give( "weapon_hg_hl2nade_tpik", 0 );
						p.Inventory.Give( "weapon_hg_hl2nade_tpik", 0 );
					}
					else if ( subClass == "shotgunner" )
					{
						p.Inventory.Give( "weapon_spas12", 3, equip: true );
						p.Inventory.Give( "weapon_hk_usp", 3 );
						p.Inventory.Give( "weapon_hg_hl2nade_tpik", 0 );
					}
					else if ( subClass == "sniper" )
					{
						p.Inventory.Give( "weapon_combinesniper", 3, equip: true );
						p.Inventory.Give( "weapon_hk_usp", 3 );
					}
					else
					{
						foreach ( var w in ZClassDatabase.Get( ZPlayerClassId.Combine ).DefaultWeapons )
							p.Inventory.Give( w, 3 );
					}
					p.Inventory.Give( "weapon_melee", 0 );
				}
				else
				{
					foreach ( var w in ZClassDatabase.Get( ZPlayerClassId.Rebel ).DefaultWeapons )
						p.Inventory.Give( w, 3 );
					if ( subClass == "medic" )
					{
						if ( p.Organism.IsValid() ) p.Organism.IsDoctor = true;
						p.Inventory.Give( "weapon_medkit_sh", 0 );
						p.Inventory.Give( "weapon_bigbandage_sh", 0 );
						p.Inventory.Give( "weapon_bloodbag", 0 );
						p.Inventory.Give( "weapon_adrenaline", 0 );
						p.Inventory.Give( "weapon_morphine", 0 );
						p.Inventory.Give( "weapon_tourniquet", 0 );
					}
					else if ( subClass == "grenadier" )
					{
						// Exact sh_rebel.lua:191: Rebel RPG starts with 0 extra rockets
						p.Inventory.Give( "weapon_hg_rebelrpg", 0 );
						p.Inventory.Give( "weapon_hg_hl2nade_tpik", 0 );
						p.Inventory.Give( "weapon_hg_hl2nade_tpik", 0 );
					}
					else if ( subClass == "sniper" )
					{
						p.Inventory.Give( "weapon_hg_crossbow", 4, equip: true );
					}
				}
				SelectBestSpawnSlot( p.Inventory );
				SendRoleIntro( p, pd );
			}
		}

		SpawnHl2Side( rebelList, true );
		SpawnHl2Side( combineList, false );
	}

	private void SetupCrisisResponse( List<ZPlayerData> players, bool freeze )
	{
		// Balanced asymmetric SWAT scaling (~38% SWAT, proportional humans across both sides, no shield subrole)
		int n = players.Count;
		int swatCount = n <= 1 ? 0 : Math.Clamp( (int)MathF.Round( n * 0.38f ), 1, Math.Min( 6, n - 1 ) );
		SplitBalancedRatio( players, swatCount, out var swatTeam, out var suspectTeam );

		bool hasAnySuspect = suspectTeam.Count > 0;
		for ( int i = 0; i < swatTeam.Count; i++ )
		{
			var pd = swatTeam[i];
			pd.Role = ZRole.SWAT;
			pd.Team = ZTeam.Police;
			pd.PlayerClass = ZPlayerClassId.SWAT;

			if ( swatTeam.Count >= 4 && i == 0 ) { _playerSubClasses[pd.GameObject.Id] = "sniper"; pd.SubClass = "sniper"; }
			else if ( i == 1 || (swatTeam.Count < 4 && i == 0) ) { _playerSubClasses[pd.GameObject.Id] = "breacher"; pd.SubClass = "breacher"; }

			if ( hasAnySuspect )
			{
				// Hold SWAT during 90s suspect barricade prep (sv_criresp.lua:150,195)
				pd.IsAlive = false;
				if ( !pd.IsBot && pd.Network.Owner is not null )
					SpawnSpectator( pd.Network.Owner );
				continue;
			}

			var p = SpawnPlayerForData( pd, ZSpawnKind.CrisisSwat, freeze, fallbackKind: ZSpawnKind.TeamB );
			if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
			EquipCrisisSwat( p, pd, _playerSubClasses.GetValueOrDefault( pd.GameObject.Id, "" ) );
			SendRoleIntro( p, pd );
		}

		for ( int i = 0; i < suspectTeam.Count; i++ )
		{
			var pd = suspectTeam[i];
			pd.Role = ZRole.Terrorist;
			pd.Team = ZTeam.Terrorist;
			pd.PlayerClass = ZPlayerClassId.Terrorist;
			var p = SpawnPlayerForData( pd, ZSpawnKind.CrisisSuspect, freeze, fallbackKind: ZSpawnKind.TeamA );
			if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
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

		_crisisSwatSpawned = !hasAnySuspect;
	}

	private static void EquipCrisisSwat( ZPlayer p, ZPlayerData pd, string subRole )
	{
		if ( !p.IsValid() || !p.Inventory.IsValid() ) return;
		p.Armor?.ClearAll();
		// CRITICAL (#220/#236): In C# ZArmorDatabase, SWAT armor is helmet5 + vest6 (NOT legacy helmet6/vest8!)
		if ( p.Armor.IsValid() )
		{
			p.Armor.Equip( "vest6" );
			p.Armor.Equip( "helmet5" );
			p.Armor.Equip( "balaclava" );
			p.Armor.Equip( "headphones1" );
		}
		p.Inventory.HasSling = true;
		p.Inventory.HasFlashlight = true;

		if ( subRole == "sniper" )
		{
			// Exact sv_criresp.lua:372: SWAT Sniper M98B gets 5 extra mags
			p.Inventory.Give( "weapon_m98b", 5, equip: true );
		}
		else
		{
			var (wep, atts) = Game.Random.FromArray( CrisisSwatPrimaries );
			var gun = p.Inventory.Give( wep, 6, equip: true );
			ApplyAttachments( gun, atts );
		}
		p.Inventory.Give( "weapon_glock17", 4 );
		p.Inventory.Give( "weapon_taser", 5 );
		p.Inventory.Give( "weapon_handcuffs", 0 );
		p.Inventory.Give( "weapon_handcuffs_key", 0 );
		p.Inventory.Give( "weapon_medkit_sh", 0 );
		p.Inventory.Give( "weapon_tourniquet", 0 );
		p.Inventory.Give( "weapon_walkie_talkie", 0 );
		p.Inventory.Give( "weapon_hg_flashbang_tpik", 0 );
		if ( subRole == "breacher" ) p.Inventory.Give( "weapon_ram", 0 );
		p.Inventory.PushSync();
		SelectBestSpawnSlot( p.Inventory );
	}

	private void DeployCrisisSwat()
	{
		_crisisSwatSpawned = true;
		CrisisSwatSpawnAt = 0f;
		var anchor = PickSpawnTransform( ZSpawnKind.CrisisSwat, ZSpawnKind.TeamB );
		int deployed = 0;
		foreach ( var pd in ZPlayerData.All().Where( p => !p.IsSpectator && p.Team == ZTeam.Police && !p.IsAlive ) )
		{
			var p = SpawnPlayerForData( pd, ZSpawnKind.CrisisSwat, freeze: false, fallbackKind: ZSpawnKind.TeamB );
			if ( !p.IsValid() ) continue;
			p.WorldPosition = SafeOffsetPosition( anchor.Position, new Vector3( (deployed % 3) * 32f - 32f, (deployed / 3) * 32f, 2f ), 14f );
			EquipCrisisSwat( p, pd, _playerSubClasses.GetValueOrDefault( pd.GameObject.Id, "" ) );
			SendRoleIntro( p, pd );
			deployed++;
		}
		if ( deployed > 0 )
		{
			PlayGlobalMountedSoundRpc( "mount://gmod/sound/snd_jack_hmcd_policesiren.wav.vsnd", 0.55f );
			BroadcastAnnouncement( "SWAT TEAMS HAVE BREACHED THE PERIMETER!", ZNotifyTone.Danger );
		}
	}

	private int GetDefenseMaxWaves() => DefenseSubMode == ZDefenseSubMode.Extended ? 12 : 6;
	private bool IsDefenseBossWave( int wave ) => DefenseSubMode == ZDefenseSubMode.Extended ? (wave % 4 == 0) : (wave % 3 == 0);
	private int GetDefenseWavePoints( int wave )
	{
		int basePts = DefenseSubMode == ZDefenseSubMode.Zombie ? 80 : DefenseSubMode == ZDefenseSubMode.Extended ? 65 : 50;
		return IsDefenseBossWave( wave ) ? basePts * 2 : basePts;
	}

	private void SetupDefense( List<ZPlayerData> players )
	{
		var humans = players.Where( p => !p.IsBot ).ToList();
		var bots = players.Where( p => p.IsBot ).ToList();
		var firstHuman = humans.FirstOrDefault();

		// Prefer bots for enemy wave slots; when mostly/all humans, fill a balanced ~1/3 enemy force (never 7v1)
		var enemySet = new HashSet<ZPlayerData>();
		if ( players.Count >= 2 )
		{
			int desiredBotEnemies = Math.Max( 1, players.Count / 2 );
			foreach ( var b in bots )
			{
				if ( enemySet.Count >= desiredBotEnemies ) break;
				enemySet.Add( b );
			}
			int minEnemies = Math.Clamp( (int)MathF.Round( players.Count / 3f ), 1, players.Count - 1 );
			for ( int i = humans.Count - 1; i >= 0 && enemySet.Count < minEnemies; i-- )
			{
				if ( humans[i] == firstHuman && humans.Count > 1 ) continue;
				enemySet.Add( humans[i] );
			}
		}

		var defenders = players.Where( p => !enemySet.Contains( p ) ).ToList();
		int medQuota = Math.Max( 1, defenders.Count / 4 );
		int engQuota = Math.Max( 1, defenders.Count / 6 );
		int medAssigned = 0, engAssigned = 0;
		bool commanderAssigned = false;

		foreach ( var pd in players )
		{
			bool isDefender = !enemySet.Contains( pd );
			if ( isDefender )
			{
				bool isCmd = !commanderAssigned && (firstHuman.IsValid() && !enemySet.Contains( firstHuman ) ? pd == firstHuman : true);
				string defRole;
				if ( isCmd )
				{
					commanderAssigned = true;
					defRole = "Commander";
					pd.Role = ZRole.Commander;
					pd.PlayerClass = ZPlayerClassId.CommanderForces;
				}
				else if ( medAssigned < medQuota )
				{
					medAssigned++;
					defRole = "Medic";
					pd.Role = ZRole.Defender;
					pd.Profession = ZProfession.Medic;
					pd.PlayerClass = ZPlayerClassId.NationalGuard;
				}
				else if ( engAssigned < engQuota )
				{
					engAssigned++;
					defRole = "Engineer";
					pd.Role = ZRole.Defender;
					pd.Profession = ZProfession.Engineer;
					pd.PlayerClass = ZPlayerClassId.NationalGuard;
				}
				else
				{
					defRole = "Soldier";
					pd.Role = ZRole.Defender;
					pd.PlayerClass = ZPlayerClassId.NationalGuard;
				}

				pd.Team = ZTeam.Rebel;
				_playerSubClasses[pd.GameObject.Id] = defRole;
				pd.SubClass = defRole;
				var p = SpawnPlayerForData( pd, ZSpawnKind.DefensePlayer, fallbackKind: ZSpawnKind.TeamA );
				if ( !p.IsValid() ) continue;
				EquipDefenseDefender( p, pd, defRole );
				if ( !pd.IsBot )
				{
					SendRoleIntro( p, pd );
					p.ChatNotice( $"Defense ({DefenseSubMode}) · Role: {defRole} · Wave 1 begins in 30s!", ZNotifyTone.Info );
				}
			}
			else
			{
				bool zomMode = DefenseSubMode == ZDefenseSubMode.Zombie;
				pd.Role = zomMode ? ZRole.Zombie : ZRole.Combine;
				pd.Team = ZTeam.Zombie;
				pd.PlayerClass = zomMode ? ZPlayerClassId.HeadcrabZombie : ZPlayerClassId.Combine;
				pd.IsAlive = false;
				if ( !pd.IsBot && pd.Network.Owner is not null )
					SpawnSpectator( pd.Network.Owner );
			}
		}
	}

	private void EquipDefenseDefender( ZPlayer p, ZPlayerData pd, string defRole )
	{
		if ( !p.IsValid() || !p.Inventory.IsValid() ) return;
		p.Armor?.ClearAll();
		if ( p.Armor.IsValid() )
		{
			p.Armor.Equip( "vest4" );
			p.Armor.Equip( "helmet1" );
		}
		p.Inventory.HasSling = true;
		p.Inventory.HasFlashlight = true;
		p.Inventory.Give( Game.Random.FromArray( DefenseWeapons ), 3, equip: true );
		p.Inventory.Give( "weapon_melee", 0 );
		p.Inventory.Give( "weapon_hg_rgd_tpik", 0 );
		p.Inventory.Give( "weapon_walkie_talkie", 0 );
		p.Inventory.Give( "weapon_bandage_sh", 0 );
		p.Inventory.Give( "weapon_tourniquet", 0 );

		if ( defRole == "Medic" )
		{
			if ( p.Organism.IsValid() ) p.Organism.IsDoctor = true;
			p.Inventory.Give( "weapon_medkit_sh", 0 );
			var bb = p.Inventory.Give( "weapon_bloodbag", 0 );
			if ( bb is not null ) bb.BloodBagType = ZBloodType.ONeg;
			p.Inventory.Give( "weapon_painkillers", 0 );
			p.Inventory.Give( "weapon_betablock", 0 );
			p.Inventory.Give( "weapon_adrenaline", 0 );
			p.Inventory.Give( "weapon_morphine", 0 );
		}
		else if ( defRole == "Engineer" )
		{
			p.Inventory.Give( "weapon_hammer", 0 );
			p.Inventory.Give( "weapon_ducttape", 0 );
			p.Inventory.Give( "weapon_hg_pipebomb_tpik", 0 );
			p.Inventory.Give( "weapon_claymore", 0 );
		}
		p.Inventory.PushSync();
		SelectBestSpawnSlot( p.Inventory );
	}

	private void SpawnNextDefenseWave( bool isInitial = false )
	{
		WaveNumber++;
		_nextWaveAt = 0f;
		NextWaveAt = 0f;
		bool boss = IsDefenseBossWave( WaveNumber );
		bool zombieWave = DefenseSubMode == ZDefenseSubMode.Zombie;

		// Authentic wave-start alert audio (#104)
		if ( boss )
			PlayGlobalMountedSoundRpc( "mount://hl2/sound/ambient/alarms/razortrain_horn1.wav.vsnd", 0.55f );
		else
		{
			PlayGlobalMountedSoundRpc( "mount://hl2/sound/ambient/alarms/klaxon1.wav.vsnd", 0.45f );
			if ( zombieWave ) PlayGlobalMountedSoundRpc( "mount://hl2/sound/npc/zombie/zombie_alert1.wav.vsnd", 0.45f );
		}

		string tag = boss ? " [BOSS WAVE]" : "";
		BroadcastAnnouncement( $"WAVE {WaveNumber}/{GetDefenseMaxWaves()}{tag} INCOMING!", ZNotifyTone.Danger );

		int idx = 0;
		foreach ( var pd in ZPlayerData.All().Where( p => !p.IsSpectator && p.Team == ZTeam.Zombie && !p.IsAlive ) )
		{
			if ( zombieWave )
			{
				// Claws-only zombies (NO weapon_sogknife!)
				pd.PlayerClass = ZPlayerClassId.HeadcrabZombie;
				pd.Role = ZRole.Zombie;
				var p = SpawnPlayerForData( pd, ZSpawnKind.DefenseEnemy, fallbackKind: ZSpawnKind.TeamB );
				if ( p.IsValid() )
				{
					p.Inventory?.ResetWithHands();
					if ( boss && idx == 0 && p.Organism.IsValid() )
					{
						p.Organism.MaxHealth = 220f;
						p.Organism.Health = 220f;
					}
				}
			}
			else
			{
				bool isBossUnit = boss && idx == 0;
				bool metro = !boss && WaveNumber <= 2 && Game.Random.Float() < 0.6f;
				pd.PlayerClass = metro ? ZPlayerClassId.Metrocop : ZPlayerClassId.Combine;
				pd.Role = metro ? ZRole.Metrocop : ZRole.Combine;
				var p = SpawnPlayerForData( pd, ZSpawnKind.DefenseEnemy, fallbackKind: ZSpawnKind.TeamB );
				if ( p.IsValid() && p.Inventory.IsValid() )
				{
					p.Inventory.HasSling = true;
					if ( isBossUnit )
					{
						if ( p.Organism.IsValid() ) { p.Organism.MaxHealth = 200f; p.Organism.Health = 200f; }
						p.Inventory.Give( "weapon_m249", 4, equip: true );
						p.Inventory.Give( "weapon_hg_hl2nade_tpik", 0 );
					}
					else
					{
						foreach ( var w in ZClassDatabase.Get( pd.PlayerClass ).DefaultWeapons )
							p.Inventory.Give( w, 3 );
					}
					SelectBestSpawnSlot( p.Inventory );
				}
			}
			idx++;
		}
	}

	private void SetupPathowogen( List<ZPlayerData> players )
	{
		int infectedCount = Math.Max( (int)MathF.Round( players.Count / 4f ), 1 );
		if ( players.Count > 1 && infectedCount >= players.Count ) infectedCount = players.Count - 1;
		SplitBalancedRatio( players, infectedCount, out var infectedTeam, out var survivorTeam );

		void SpawnPathoSide( List<ZPlayerData> side, bool inf )
		{
			for ( int i = 0; i < side.Count; i++ )
			{
				var pd = side[i];
				pd.Role = inf ? ZRole.Infected : ZRole.Innocent;
				pd.Team = inf ? ZTeam.Infected : ZTeam.Innocent;
				pd.PlayerClass = inf ? ZPlayerClassId.Furry : ZPlayerClassId.Default;
				var p = SpawnPlayerForData( pd, inf ? ZSpawnKind.Zombie : ZSpawnKind.Player, fallbackKind: inf ? ZSpawnKind.TeamB : null );
				if ( !p.IsValid() || !p.Inventory.IsValid() || !p.Organism.IsValid() ) continue;
				if ( inf )
				{
					// Claws-only Pathowogen infected (NO weapon_sogknife), CNeg blood, inbuilt protovisor once in DB
					p.Organism.BloodType = ZBloodType.CNeg;
					p.Inventory.ResetWithHands();
					p.Armor?.Equip( "protovisor" );
				}
				else
				{
					// Survivors spawn unarmed (sv_uwu.lua)
					p.Inventory.ResetWithHands();
				}
				SendRoleIntro( p, pd );
			}
		}

		SpawnPathoSide( infectedTeam, true );
		SpawnPathoSide( survivorTeam, false );
	}

	private void SetupSuperfighters( List<ZPlayerData> players )
	{
		foreach ( var pd in players )
		{
			pd.Role = ZRole.Fighter;
			pd.Team = ZTeam.Neutral;
			pd.PlayerClass = ZPlayerClassId.Default;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
			if ( !p.IsValid() || !p.Inventory.IsValid() || !p.Organism.IsValid() ) continue;
			p.Organism.Superfighter = true;
			p.Organism.RecoilMul = 0.25f;
			p.Inventory.ResetWithHands();
			p.Inventory.HasSling = true;
			p.Inventory.Give( "weapon_walkie_talkie", 0 );
			p.Inventory.SelectSlot( 0 );
			SendRoleIntro( p, pd );
		}
		_nextLootTick = Time.Now + 2f;
	}

	private void SetupScugArena( List<ZPlayerData> players )
	{
		foreach ( var pd in players )
		{
			pd.Role = ZRole.Slugcat;
			pd.Team = ZTeam.Neutral;
			pd.PlayerClass = ZPlayerClassId.Slugcat;
			pd.SlugcatVariant = Game.Random.Int( 0, ZGModCatalog.SlugcatModels.Length - 1 );
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
			if ( !p.IsValid() || !p.Inventory.IsValid() || !p.Organism.IsValid() ) continue;
			// Gourmand 3x melee, Saint 0.05x melee, Rivulet speed/jump are applied by ZWeaponController.Combat & ZPlayer.Movement from SlugcatVariant
			if ( pd.SlugcatVariant == 2 ) p.Organism.StaminaExhaustMul = 2f;
			p.Inventory.ResetWithHands();
			if ( pd.SlugcatVariant == 0 )
			{
				p.Inventory.Give( "weapon_hg_spear", 0, equip: true );
			}
			else if ( pd.SlugcatVariant == 4 )
			{
				// Saint: prefer weapon_hg_legacy_grenade_impact once added to ZWeaponDatabase, fallback to M67
				if ( p.Inventory.Give( "weapon_hg_legacy_grenade_impact", 0 ) is null )
					p.Inventory.Give( "weapon_hg_grenade_tpik", 0 );
			}
			if ( !pd.IsBot )
			{
				SendRoleIntro( p, pd );
				p.ChatNotice( $"Variant: {ZGModCatalog.SlugcatNames[pd.SlugcatVariant]} — Fight starts after countdown!", ZNotifyTone.Info );
			}
		}
	}

	private int GetCoopMapTier()
	{
		var m = (CurrentMapName ?? "").ToLowerInvariant();
		if ( m.StartsWith( "d1_trainstation_01" ) || m.StartsWith( "d1_trainstation_02" ) || m.StartsWith( "d1_trainstation_03" )
			|| m.StartsWith( "d1_trainstation_04" ) || m.StartsWith( "d1_trainstation_05" ) )
			return 0; // citizen (unarmed)
		if ( m.StartsWith( "d1_trainstation_06" ) || m.StartsWith( "d1_canals_" ) || m.StartsWith( "d1_eli_01" ) )
			return 1; // refugee
		return 2; // rebel
	}

	private void SetupCoop( List<ZPlayerData> players )
	{
		var humans = players.Where( p => !p.IsBot ).ToList();
		var bots = players.Where( p => p.IsBot ).ToList();
		var gordon = humans.FirstOrDefault() ?? players[0];
		int medCap = Math.Clamp( players.Count / 5, 1, 3 );
		int grenCap = medCap;
		int meds = 0, grens = 0;

		int tier = GetCoopMapTier();
		bool rebelTier = tier >= 2;

		// Prefer bots for Combine enemy slots; when mostly/all humans, scale enemy slots (~1/3) while keeping Gordon on Resistance
		var enemySet = new HashSet<ZPlayerData>();
		if ( players.Count >= 2 )
		{
			int desiredBotEnemies = Math.Max( 1, players.Count / 2 );
			foreach ( var b in bots )
			{
				if ( b == gordon || enemySet.Count >= desiredBotEnemies ) continue;
				enemySet.Add( b );
			}
			int minEnemies = Math.Clamp( (int)MathF.Round( players.Count / 3f ), 1, players.Count - 1 );
			for ( int i = humans.Count - 1; i >= 0 && enemySet.Count < minEnemies; i-- )
			{
				if ( humans[i] == gordon ) continue;
				enemySet.Add( humans[i] );
			}
		}

		foreach ( var pd in players )
		{
			bool isAlly = !enemySet.Contains( pd ) || pd == gordon;
			if ( isAlly )
			{
				pd.Team = ZTeam.Rebel;
				string coopSub = "";
				if ( pd == gordon )
				{
					pd.Role = ZRole.Freeman;
					pd.PlayerClass = tier == 0 ? ZPlayerClassId.Default : ZPlayerClassId.Gordon;
					pd.Profession = ZProfession.Civilian;
				}
				else if ( tier == 0 )
				{
					pd.Role = ZRole.Innocent;
					pd.PlayerClass = ZPlayerClassId.Default;
					pd.Profession = ZProfession.Civilian;
				}
				else if ( meds < medCap )
				{
					meds++;
					coopSub = "medic";
					pd.Role = ZRole.Rebel;
					// Keep Rebel/Refuge class + rifle/armor instead of Doctor (sv_coop.lua:352-360)
					pd.PlayerClass = rebelTier ? ZPlayerClassId.Rebel : ZPlayerClassId.Refuge;
					pd.Profession = ZProfession.Medic;
				}
				else if ( grens < grenCap )
				{
					grens++;
					coopSub = "grenadier";
					pd.Role = ZRole.Grenadier;
					pd.PlayerClass = rebelTier ? ZPlayerClassId.Rebel : ZPlayerClassId.Refuge;
					pd.Profession = ZProfession.Civilian;
				}
				else
				{
					pd.Role = ZRole.Rebel;
					pd.PlayerClass = rebelTier ? ZPlayerClassId.Rebel : ZPlayerClassId.Refuge;
					pd.Profession = ZProfession.Civilian;
				}
				if ( !string.IsNullOrEmpty( coopSub ) )
				{
					_playerSubClasses[pd.GameObject.Id] = coopSub;
					pd.SubClass = coopSub;
				}

				var p = SpawnPlayerForData( pd, ZSpawnKind.CoopPlayer, fallbackKind: ZSpawnKind.TeamA );
				if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
				if ( tier == 0 )
				{
					p.Inventory.ResetWithHands();
					SendRoleIntro( p, pd );
					continue;
				}

				p.Inventory.HasSling = true;
				p.Inventory.HasFlashlight = true;
				foreach ( var w in ZClassDatabase.Get( pd.PlayerClass ).DefaultWeapons ) p.Inventory.Give( w, 3 );
				if ( coopSub == "medic" )
				{
					if ( p.Organism.IsValid() ) p.Organism.IsDoctor = true;
					p.Inventory.Give( "weapon_medkit_sh", 0 );
					p.Inventory.Give( "weapon_bandage_sh", 0 );
					p.Inventory.Give( "weapon_bigbandage_sh", 0 );
					p.Inventory.Give( "weapon_tourniquet", 0 );
					p.Inventory.Give( "weapon_bloodbag", 0 );
					p.Inventory.Give( "weapon_painkillers", 0 );
					p.Inventory.Give( "weapon_morphine", 0 );
					p.Inventory.Give( "weapon_adrenaline", 0 );
					p.Inventory.Give( "weapon_naloxone", 0 );
					p.Inventory.Give( "weapon_mannitol", 0 );
					p.Inventory.Give( "weapon_needle", 0 );
				}
				else if ( coopSub == "grenadier" )
				{
					// Exact sh_rebel.lua:191: Rebel RPG starts with 0 extra rockets
					p.Inventory.Give( "weapon_hg_rebelrpg", 0 );
					p.Inventory.Give( "weapon_claymore", 0 );
					p.Inventory.Give( "weapon_traitor_ied", 0 );
					p.Inventory.Give( "weapon_hg_slam", 0 );
					p.Inventory.Give( "weapon_hg_pipebomb_tpik", 0 );
					p.Inventory.Give( "weapon_revolver357", 3 );
					p.Inventory.Give( "weapon_hg_hl2nade_tpik", 0 );
				}
				SelectBestSpawnSlot( p.Inventory );
				SendRoleIntro( p, pd );
			}
			else
			{
				pd.Team = ZTeam.Combine;
				bool metro = !rebelTier || Game.Random.Float() < 0.4f;
				pd.Role = metro ? ZRole.Metrocop : ZRole.Combine;
				pd.PlayerClass = metro ? ZPlayerClassId.Metrocop : ZPlayerClassId.Combine;
				pd.IsAlive = false;
				if ( !pd.IsBot && pd.Network.Owner is not null ) SpawnSpectator( pd.Network.Owner );
			}
		}

		// Spawn sparse GitHub-exact Co-op supplies near CoopPlayer/TeamA (sv_coop.lua:57-117, 4 items max)
		for ( int i = 0; i < 4; i++ )
		{
			var origin = PickSpawnTransform( ZSpawnKind.CoopPlayer, ZSpawnKind.TeamA ).Position;
			var pos = SafeOffsetPosition( origin, new Vector3( Game.Random.Float( -90f, 90f ), Game.Random.Float( -90f, 90f ), 18f ), 8f );
			var (lKind, lId, lAmt) = ZLootTables.RollCoopLoot( rebelTier );
			ZLootSpawner.SpawnRolledItem( Scene, lKind, lId, lAmt, pos, ModeId, HomicideSubMode );
		}
	}

	private void SpawnNextCoopWave()
	{
		WaveNumber++;
		_nextWaveAt = Time.Now + 3f;
		BroadcastAnnouncement( $"CO-OP SECTOR {WaveNumber} — COMBINE INCOMING!", ZNotifyTone.Danger );
		bool heavy = WaveNumber >= 2;
		foreach ( var pd in ZPlayerData.All().Where( p => !p.IsSpectator && p.Team == ZTeam.Combine && !p.IsAlive ) )
		{
			pd.PlayerClass = heavy && Game.Random.Float() < 0.65f ? ZPlayerClassId.Combine : (Game.Random.Float() < 0.75f ? ZPlayerClassId.Metrocop : ZPlayerClassId.HeadcrabZombie);
			pd.Role = pd.PlayerClass == ZPlayerClassId.Combine ? ZRole.Combine : pd.PlayerClass == ZPlayerClassId.Metrocop ? ZRole.Metrocop : ZRole.Zombie;
			var p = SpawnPlayerForData( pd, ZSpawnKind.CoopEnemy, fallbackKind: ZSpawnKind.TeamB );
			if ( !p.IsValid() || !p.Inventory.IsValid() ) continue;
			if ( pd.PlayerClass == ZPlayerClassId.HeadcrabZombie )
			{
				p.Inventory.ResetWithHands();
			}
			else
			{
				foreach ( var w in ZClassDatabase.Get( pd.PlayerClass ).DefaultWeapons ) p.Inventory.Give( w, 3 );
				SelectBestSpawnSlot( p.Inventory );
			}
		}
		SaveCoopSession();
	}

	private void SaveCoopSession()
	{
		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			var snap = new
			{
				Map = CurrentMapName,
				Wave = WaveNumber,
				SavedAt = DateTime.UtcNow.ToString( "O" ),
				Players = ZPlayerData.All().Where( p => !p.IsBot ).Select( p => new { p.DisplayName, Role = p.Role.ToString(), p.Experience, p.Kills, p.Deaths } ).ToList()
			};
			FileSystem.Data.WriteJson( "zcity/coop_session.json", snap );
		}
		catch { }
	}

	private void Server_RequestPossessAllyBot( Vector3 specPos )
	{
		if ( ModeId != ZGameModeId.Coop || State != ZRoundState.Active || Rpc.Caller is null ) return;
		var pd = ZPlayerData.For( Rpc.Caller );
		if ( !pd.IsValid() || pd.IsAlive || pd.IsSpectator ) return;
		int used = _coopPossessions.GetValueOrDefault( Rpc.Caller.Id );
		if ( used >= 3 ) return;

		// Prefer closest living Rebel ally bot; only allow possessing an enemy bot if >= 1 Rebel remains alive
		var nearbyBots = Scene.GetAllComponents<ZPlayer>()
			.Where( p => p.IsValid() && p.IsBot && p.Organism is { Alive: true } && p.WorldPosition.Distance( specPos ) <= 350f )
			.OrderBy( p => p.WorldPosition.Distance( specPos ) )
			.ToList();
		var bot = nearbyBots.FirstOrDefault( p => p.Team == ZTeam.Rebel );
		if ( !bot.IsValid() )
		{
			bool anyLivingRebel = ZPlayerData.All().Any( x => !x.IsSpectator && x.Team == ZTeam.Rebel && IsActiveCombatant( x ) );
			if ( anyLivingRebel )
				bot = nearbyBots.FirstOrDefault();
		}
		if ( !bot.IsValid() ) return;

		_coopPossessions[Rpc.Caller.Id] = used + 1;
		var tf = bot.WorldTransform;
		var items = bot.Inventory.IsValid() ? bot.Inventory.Items.ToList() : new();
		var ammo = bot.Inventory.IsValid()
			? new Dictionary<string, int>( bot.Inventory.Ammo, StringComparer.OrdinalIgnoreCase )
			: new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		bool hasSling = bot.Inventory.IsValid() && bot.Inventory.HasSling;
		bool hasFlashlight = bot.Inventory.IsValid() && bot.Inventory.HasFlashlight;
		var armors = new List<(string Id, float Dur)>();
		if ( bot.Armor.IsValid() )
		{
			if ( !string.IsNullOrEmpty( bot.Armor.HeadId ) ) armors.Add( (bot.Armor.HeadId, bot.Armor.HeadDur) );
			if ( !string.IsNullOrEmpty( bot.Armor.FaceId ) ) armors.Add( (bot.Armor.FaceId, bot.Armor.FaceDur) );
			if ( !string.IsNullOrEmpty( bot.Armor.EyesId ) ) armors.Add( (bot.Armor.EyesId, bot.Armor.EyesDur) );
			if ( !string.IsNullOrEmpty( bot.Armor.EarsId ) ) armors.Add( (bot.Armor.EarsId, bot.Armor.EarsDur) );
			if ( !string.IsNullOrEmpty( bot.Armor.TorsoId ) ) armors.Add( (bot.Armor.TorsoId, bot.Armor.TorsoDur) );
			if ( !string.IsNullOrEmpty( bot.Armor.BackpackId ) ) armors.Add( (bot.Armor.BackpackId, bot.Armor.BackpackDur) );
		}
		var hp = bot.Organism.Health;
		var blood = bot.Organism.Blood;
		var cls = bot.PlayerClass;
		var botTeam = bot.Team;
		var botRole = bot.Role;
		var botPd = bot.PlayerData;
		if ( botPd.IsValid() ) { botPd.IsAlive = false; botPd.ActivePlayer = null; }
		bot.GameObject.Destroy();

		pd.Team = botTeam;
		pd.Role = botRole;
		pd.PlayerClass = cls;
		var p = SpawnPlayerForData( pd, botTeam == ZTeam.Rebel ? ZSpawnKind.TeamA : ZSpawnKind.TeamB );
		if ( p.IsValid() && p.Inventory.IsValid() && p.Organism.IsValid() )
		{
			p.WorldTransform = tf;
			p.Organism.Health = hp;
			p.Organism.Blood = blood;
			p.Armor?.ClearAll();
			if ( p.Armor.IsValid() )
			{
				foreach ( var (aid, adur) in armors )
					p.Armor.Equip( aid, adur, dropExisting: false );
			}
			p.Inventory.ResetWithHands();
			p.Inventory.HasSling = hasSling;
			p.Inventory.HasFlashlight = hasFlashlight;
			if ( cls != ZPlayerClassId.HeadcrabZombie )
			{
				foreach ( var it in items )
					if ( it is not null && it.WeaponId != "weapon_hands_sh" ) p.Inventory.Give( it.WeaponId, 0, customItem: it );
				foreach ( var kv in ammo )
					p.Inventory.AddAmmo( kv.Key, kv.Value );
				p.Inventory.PushSync();
				SelectBestSpawnSlot( p.Inventory );
			}
			p.ChatNotice( $"Took control of {ZMath.RoleTitle( botRole )} ({3 - (used + 1)} left).", ZNotifyTone.Good );
		}
	}

	private void SetupSandbox( List<ZPlayerData> players )
	{
		bool allowFree = ZConVars.AdminToolsEnabled;
		foreach ( var pd in players )
		{
			pd.Role = allowFree ? ZRole.Sandbox : ZRole.Innocent;
			pd.Team = ZTeam.Neutral;
			pd.PlayerClass = ZPlayerClassId.Default;
			pd.Money = allowFree ? 99999 : 0;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Player );
			if ( !p.IsValid() ) continue;
			if ( allowFree )
			{
				GiveSandboxLoadout( p, pd.IsBot );
				SendRoleIntro( p, pd );
			}
			else
			{
				p.Armor?.ClearAll();
				p.Inventory?.ResetWithHands();
			}
		}
	}

	private ZPlayer SelectBestFearVictim( List<ZPlayerData> alive )
	{
		var candidates = alive.Where( p => p.Role == ZRole.Innocent && p.ActivePlayer.IsValid() && p.ActivePlayer.Organism is { Alive: true } ).ToList();
		if ( candidates.Count == 0 ) return null;

		ZPlayer best = null;
		float bestScore = -1f;
		foreach ( var pd in candidates )
		{
			var ply = pd.ActivePlayer;
			float score = Game.Random.Float( 0f, 15f );
			if ( !pd.IsBot ) score += 20f;
			if ( !ply.FlashlightOn ) score += 25f;
			if ( ply.Organism.Health < 85f || ply.Organism.Blood < 4400f ) score += 20f;
			if ( ply.GetVelocity().Length < 25f ) score += 15f;

			float nearestAlly = float.MaxValue;
			foreach ( var other in candidates )
			{
				if ( other == pd || !other.ActivePlayer.IsValid() ) continue;
				float d = ply.WorldPosition.Distance( other.ActivePlayer.WorldPosition );
				if ( d < nearestAlly ) nearestAlly = d;
			}
			if ( nearestAlly > 450f ) score += MathF.Min( 40f, (nearestAlly - 450f) * 0.04f );

			if ( score > bestScore ) { bestScore = score; best = ply; }
		}
		return best;
	}

	private void TickFearDirector( List<ZPlayerData> alive )
	{
		// Ambient poltergeist & horror events (sv_fear.lua:27-84)
		if ( Time.Now >= _nextFearStuffTick )
		{
			_nextFearStuffTick = Time.Now + Game.Random.Float( 6f, 14f );
			int ev = Game.Random.Int( 0, 3 );
			if ( ev == 0 )
			{
				var doors = Scene.GetAllComponents<ZDoor>().Where( d => d.IsValid() && !d.IsBroken ).ToList();
				if ( doors.Count > 0 )
					Game.Random.FromList( doors ).Toggle( null );
			}
			else if ( ev == 1 )
			{
				var props = Scene.GetAllComponents<Rigidbody>()
					.Where( r => r.IsValid() && r.MotionEnabled && r.GetComponentInParent<ZPlayer>() is null && r.GetComponentInParent<ZCorpse>() is null )
					.ToList();
				if ( props.Count > 0 )
				{
					var rb = Game.Random.FromList( props );
					rb.Velocity = new Vector3( Game.Random.Float( -500f, 500f ), Game.Random.Float( -500f, 500f ), Game.Random.Float( 120f, 420f ) );
				}
			}
			else if ( ev == 2 )
			{
				var doors = Scene.GetAllComponents<ZDoor>().Where( d => d.IsValid() && !d.IsBroken && !d.IsOpen ).ToList();
				if ( doors.Count > 0 )
					BroadcastSound3D( ZGModAssets.SndCryStalker, Game.Random.FromList( doors ).WorldPosition + Vector3.Up * 44f, 0.5f, Game.Random.Float( 0.85f, 1.0f ), 1100f );
			}
			else
			{
				var victim = SelectBestFearVictim( alive );
				if ( victim.IsValid() && !victim.IsBot )
				{
					victim.TriggerFearBlackoutRpc( 1.6f );
					victim.Notify( "Did you hear that...?", ZNotifyTone.Danger, 3f );
				}
			}
		}

		// Spawn ZFearStalker behind best victim
		if ( Time.Now >= _nextFearEvent )
		{
			_nextFearEvent = Time.Now + Game.Random.Float( 18f, 32f );
			var target = SelectBestFearVictim( alive );
			if ( target.IsValid() )
			{
				var stalker = ZFearStalker.SpawnBehind( Scene, target );
				if ( stalker.IsValid() )
				{
					_hasActiveFearStalker = true;
					target.Notify( "Something is standing behind you...", ZNotifyTone.Danger, 4f );
				}
			}
		}
	}


	private void TickActiveMode()
	{
		FillNonSpectatorPlayers( _tickAllPlayers );
		_tickAlivePlayers.Clear();
		for ( int i = 0; i < _tickAllPlayers.Count; i++ )
		{
			var pd = _tickAllPlayers[i];
			if ( IsActiveCombatant( pd ) ) _tickAlivePlayers.Add( pd );
		}
		var all = _tickAllPlayers;
		var alive = _tickAlivePlayers;

		// CrisisResponse delayed SWAT deployment after 90s suspect barricade prep
		if ( ModeId == ZGameModeId.CrisisResponse && !_crisisSwatSpawned && _crisisSwatSpawnAt > 0f && Time.Now >= _crisisSwatSpawnAt )
		{
			DeployCrisisSwat();
		}

		// Police / SWAT / National Guard reinforcements
		if ( _policeAt > 0f && !PoliceSpawned && Time.Now >= _policeAt )
		{
			bool isGangSwat = ModeId == ZGameModeId.GangWars;
			bool isNg = ModeId == ZGameModeId.Homicide && HomicideSubMode == ZHomicideSubMode.StateOfEmergency;
			int spawned = SpawnReinforcements( isSwat: isGangSwat, isNg: isNg, isGangWarsRaid: isGangSwat );
			if ( spawned > 0 )
			{
				PoliceSpawned = true;
				_spawnedPoliceCount = spawned;
			}
			else
			{
				// CRITICAL BUG FIX (#158): Never mark PoliceSpawned=true when 0 dead players spawned!
				_policeAt = Time.Now + 10f;
			}
		}
		if ( PoliceSpawned && !SwatSpawned && _spawnedPoliceCount > 0 && ModeId == ZGameModeId.Homicide && HomicideSubMode != ZHomicideSubMode.StateOfEmergency )
		{
			int alivePolice = 0;
			for ( int i = 0; i < alive.Count; i++ )
				if ( alive[i].Role == ZRole.Police ) alivePolice++;
			if ( alivePolice == 0 && _swatAt <= 0f ) _swatAt = Time.Now + 60f;
			if ( _swatAt > 0f && Time.Now >= _swatAt )
			{
				int spawnedSwat = SpawnReinforcements( isSwat: true, isNg: false );
				if ( spawnedSwat > 0 ) SwatSpawned = true;
				else _swatAt = Time.Now + 10f;
			}
		}

		// Crisis Response perimeter sniper (.338: 180 dmg, 32.2 pen, 30% headshot, skips handcuffed suspects)
		if ( ModeId == ZGameModeId.CrisisResponse && Time.Now >= _nextSniperTick )
		{
			_nextSniperTick = Time.Now + 3f;
			float warnRadius = _mapPlayRadius;
			float killRadius = _mapPlayRadius + 100f;
			var zcFlat = ZoneCenter.WithZ( 0 );
			for ( int i = 0; i < alive.Count; i++ )
			{
				var p = alive[i].ActivePlayer;
				if ( p.IsValid() && p.Team == ZTeam.Terrorist && p.Organism.IsValid() && p.Organism.Alive && !p.Organism.Handcuffed )
				{
					float d = p.WorldPosition.WithZ( 0 ).Distance( zcFlat );
					if ( d > warnRadius )
					{
						p.ChatNotice( "PERIMETER SNIPER WARNING — GET BACK INSIDE!", ZNotifyTone.Danger, silent: false, key: "sniper", cooldown: 4f );
						if ( d > killRadius )
						{
							bool head = Game.Random.Float() < 0.30f;
							BroadcastSound3D( ZSounds.SniperShoot, p.WorldPosition + Vector3.Up * 300f, 1f, 1f, 3200f );
							p.Organism.ApplyDamage( new ZDamageRequest
							{
								Amount = 180f,
								Type = ZDamageType.Sniper,
								Position = p.WorldPosition + Vector3.Up * (head ? 62f : 44f),
								HitGroup = head ? ZHitGroup.Head : ZHitGroup.Chest,
								Penetration = 32.2f,
								WeaponId = "perimeter_sniper"
							} );
						}
					}
				}
			}
		}

		// DM shrinking zone and instant-kill enforcement run every frame in Server_OnUpdate().

		// Periodic loot prop spawn: 1 new container every 60s after round starts (exact user spec + sv_lootspawn.lua)
		if ( ZLootTables.ModeHasLootProps( ModeId, HomicideSubMode ) && _nextLootPropTick > 0f && Time.Now >= _nextLootPropTick )
		{
			_nextLootPropTick = Time.Now + ZLootSpawner.PeriodicLootPropInterval;
			ZLootSpawner.TrySpawnPeriodicLootProp( Scene, ModeId, HomicideSubMode );
		}

		// Loose ground pickup drip strictly for Superfighters (noBoxes = true; container modes spawn loot props instead)
		if ( ModeId == ZGameModeId.Superfighters && Time.Now >= _nextLootTick )
		{
			_nextLootTick = Time.Now + 4f;
			int activePickups = 0;
			foreach ( var pk in Scene.GetAllComponents<ZWorldPickup>() )
				if ( pk.IsValid() ) activePickups++;
			if ( activePickups < ZLootSpawner.MaxActiveMapPickups )
			{
				var pos = PickSpawnTransform( ZSpawnKind.LootAny ).Position + Vector3.Up * 12f;
				var (lKind, lId, lAmt) = ZLootTables.RollLoot( ZSpawnKind.LootAny, ModeId, HomicideSubMode );
				ZLootSpawner.SpawnRolledItem( Scene, lKind, lId, lAmt, pos, ModeId, HomicideSubMode );
			}
		}

		// Homicide Fear AI Horror Director
		if ( IsFearMode )
		{
			TickFearDirector( alive );
			// PvE survival mode: end immediately even for solo players once all innocents fall
			bool anyInn = false;
			for ( int i = 0; i < alive.Count; i++ )
				if ( alive[i].Role == ZRole.Innocent ) { anyInn = true; break; }
			if ( all.Count >= 1 && !anyInn )
				ForceEndRound( "THE ENTITY CLAIMS ALL", ZTeam.Traitor );
			return;
		}

		// Win condition checks (only if >= 2 participants so solo players aren't instantly ended)
		if ( all.Count < 2 || ModeId == ZGameModeId.Sandbox ) return;

		if ( ModeId == ZGameModeId.Homicide && HomicideSubMode != ZHomicideSubMode.Fear )
		{
			// Handcuffed traitors count as neutralized; Police/SWAT/NG excluded from aliveInnocents (sv_homicide.lua:882-906)
			bool anyTraitor = false, anyInnocent = false;
			for ( int i = 0; i < alive.Count; i++ )
			{
				var pd = alive[i];
				if ( pd.Role == ZRole.Traitor ) anyTraitor = true;
				if ( pd.Team == ZTeam.Innocent ) anyInnocent = true;
			}
			if ( !anyTraitor ) ForceEndRound( "INNOCENTS WIN", ZTeam.Innocent );
			else if ( !anyInnocent ) ForceEndRound( "TRAITORS WIN", ZTeam.Traitor );
		}
		else if ( ModeId is ZGameModeId.DM or ZGameModeId.Superfighters or ZGameModeId.ScugArena )
		{
			if ( alive.Count <= 1 )
			{
				var w = alive.Count == 1 ? alive[0] : null;
				if ( ModeId == ZGameModeId.ScugArena && w.IsValid() )
				{
					w.Experience += 175;
					w.Skill += 0.25f;
				}
				ForceEndRound( w.IsValid() ? $"WINNER: {w.DisplayName}" : "DRAW", w.IsValid() ? ZTeam.Neutral : ZTeam.None );
			}
		}
		else if ( ModeId == ZGameModeId.Coop )
		{
			bool anyAlly = false, hasEnemyPool = false, anyEnemyLiving = false;
			for ( int i = 0; i < alive.Count; i++ )
				if ( alive[i].Team == ZTeam.Rebel ) { anyAlly = true; break; }
			for ( int i = 0; i < all.Count; i++ )
			{
				if ( all[i].Team == ZTeam.Combine )
				{
					hasEnemyPool = true;
					if ( all[i].IsAlive ) anyEnemyLiving = true;
				}
			}
			if ( !anyAlly ) ForceEndRound( $"RESISTANCE FALLEN — SECTOR {WaveNumber}", ZTeam.Combine );
			else if ( hasEnemyPool && !anyEnemyLiving && Time.Now >= _nextWaveAt )
			{
				if ( WaveNumber >= 4 ) ForceEndRound( "SECTOR CLEARED — RESISTANCE WINS!", ZTeam.Rebel );
				else SpawnNextCoopWave();
			}
		}
		else if ( ModeId == ZGameModeId.Defense )
		{
			bool anyDef = false, hasEnemyPool = false, anyEnemyLiving = false;
			for ( int i = 0; i < alive.Count; i++ )
				if ( alive[i].Team == ZTeam.Rebel ) { anyDef = true; break; }
			for ( int i = 0; i < all.Count; i++ )
			{
				if ( all[i].Team == ZTeam.Zombie )
				{
					hasEnemyPool = true;
					if ( all[i].IsAlive ) anyEnemyLiving = true;
				}
			}
			if ( !anyDef ) ForceEndRound( $"OVERRUN ON WAVE {WaveNumber}", ZTeam.Zombie );
			else if ( hasEnemyPool && !anyEnemyLiving )
			{
				if ( WaveNumber >= GetDefenseMaxWaves() )
				{
					ForceEndRound( $"DEFENDERS SURVIVED ALL {GetDefenseMaxWaves()} WAVES!", ZTeam.Rebel );
				}
				else if ( _nextWaveAt <= 0f )
				{
					// Award wave points on wave completion + 60s intermission (sv_defense.lua)
					int pts = GetDefenseWavePoints( WaveNumber );
					CommanderPoints += pts;
					_nextWaveAt = Time.Now + 60f;
					NextWaveAt = _nextWaveAt;
					BroadcastAnnouncement( $"WAVE {WaveNumber} CLEARED! +{pts} CP — Next wave in 60s!", ZNotifyTone.Good );
				}
				else if ( Time.Now >= _nextWaveAt )
				{
					SpawnNextDefenseWave( isInitial: false );
				}
			}
		}
		else
		{
			// Team elimination (TDM, CStrike, Riot, GangWars, CrisisResponse, HL2DM, Pathowogen)
			if ( ModeId == ZGameModeId.CrisisResponse && !_crisisSwatSpawned )
			{
				bool anySuspect = false;
				for ( int i = 0; i < alive.Count; i++ )
					if ( alive[i].Team == ZTeam.Terrorist ) { anySuspect = true; break; }
				if ( !anySuspect )
					ForceEndRound( "POLICE WIN", ZTeam.Police );
				return;
			}

			ZTeam firstTeam = ZTeam.None;
			int distinctTeams = 0;
			for ( int i = 0; i < alive.Count; i++ )
			{
				var t = alive[i].Team;
				if ( t == ZTeam.None || t == ZTeam.Neutral ) continue;
				if ( distinctTeams == 0 ) { firstTeam = t; distinctTeams = 1; }
				else if ( t != firstTeam ) { distinctTeams = 2; break; }
			}

			if ( distinctTeams <= 1 )
			{
				bool cstrikeBombPlanted = false;
				if ( ModeId == ZGameModeId.CStrike )
				{
					foreach ( var b in Scene.GetAllComponents<ZBombEntity>() )
					{
						if ( b.IsValid() && b.IsPlanted ) { cstrikeBombPlanted = true; break; }
					}
				}
				if ( distinctTeams == 1 )
				{
					if ( cstrikeBombPlanted && firstTeam == ZTeam.Police )
						return;
					ForceEndRound( $"{firstTeam.ToString().ToUpper()} WIN", firstTeam );
				}
				else
				{
					if ( cstrikeBombPlanted )
						ForceEndRound( "TERRORISTS WIN (BOMB UNCONTESTED)", ZTeam.Terrorist );
					else
						ForceEndRound( "DRAW", ZTeam.None );
				}
			}
		}
	}

	private int SpawnReinforcements( bool isSwat, bool isNg, bool isGangWarsRaid = false )
	{
		int cap = isGangWarsRaid ? 4 : isNg ? 6 : isSwat ? 5 : 4;
		var dead = ZPlayerData.All().Where( p => !p.IsSpectator && !p.IsAlive && p.Role != ZRole.Traitor ).Take( cap ).ToList();
		if ( dead.Count == 0 ) return 0;

		// Authentic reinforcement audio (#104): Police -> policesiren, SWAT/NG -> heli2
		if ( isSwat || isNg )
			PlayGlobalMountedSoundRpc( "mount://gmod/sound/snd_jack_hmcd_heli2.mp3.vsnd", 0.55f );
		else
			PlayGlobalMountedSoundRpc( "mount://gmod/sound/snd_jack_hmcd_policesiren.wav.vsnd", 0.55f );

		string label = isNg ? "NATIONAL GUARD" : isSwat ? "SWAT" : "POLICE";
		BroadcastAnnouncement( $"{label} UNITS HAVE ARRIVED!", ZNotifyTone.Info );

		// Spawn entire squad grouped near one spawn point (sv_homicide.lua:1003-1008)
		var anchor = PickSpawnTransform( ZSpawnKind.Police, ZSpawnKind.TeamB );
		int spawned = 0;

		for ( int i = 0; i < dead.Count; i++ )
		{
			var pd = dead[i];
			pd.Role = isNg ? ZRole.NationalGuard : isSwat ? ZRole.SWAT : ZRole.Police;
			pd.Team = ZTeam.Police;
			pd.PlayerClass = isNg ? ZPlayerClassId.NationalGuard : isSwat ? ZPlayerClassId.SWAT : ZPlayerClassId.Police;
			var p = SpawnPlayerForData( pd, ZSpawnKind.Police, fallbackKind: ZSpawnKind.TeamB );
			if ( !p.IsValid() || !p.Inventory.IsValid() || !p.Organism.IsValid() ) continue;

			p.WorldPosition = SafeOffsetPosition( anchor.Position, new Vector3( (i % 3) * 30f - 30f, (i / 3) * 30f, 2f ), 14f );
			p.Armor?.ClearAll();
			p.Inventory.HasFlashlight = true;

			if ( isGangWarsRaid )
			{
				p.Inventory.HasSling = true;
				if ( p.Armor.IsValid() ) { p.Armor.Equip( "vest4" ); p.Armor.Equip( "helmet1" ); }
				p.Inventory.Give( "weapon_ar15", 3, equip: true );
				p.Inventory.Give( "weapon_medkit_sh", 0 );
				p.Inventory.Give( "weapon_tourniquet", 0 );
				p.Inventory.Give( "weapon_hg_flashbang_tpik", 0 );
			}
			else if ( isNg )
			{
				p.Organism.RecoilMul = 0.5f;
				p.Inventory.HasSling = true;
				if ( p.Armor.IsValid() ) { p.Armor.Equip( "vest4" ); p.Armor.Equip( "helmet1" ); p.Armor.Equip( "headphones1" ); }
				p.Inventory.Give( i == 0 ? "weapon_m249" : "weapon_m4a1", 3, equip: true );
				p.Inventory.Give( "weapon_m9beretta", 3 );
				p.Inventory.Give( "weapon_melee", 0 );
				p.Inventory.Give( "weapon_handcuffs", 0 );
				p.Inventory.Give( "weapon_handcuffs_key", 0 );
				p.Inventory.Give( "weapon_walkie_talkie", 0 );
				p.Inventory.Give( "weapon_bandage_sh", 0 );
				p.Inventory.Give( "weapon_medkit_sh", 0 );
				p.Inventory.Give( "weapon_taser", 2 );
			}
			else if ( isSwat )
			{
				p.Organism.RecoilMul = 0.6f;
				p.Inventory.HasSling = true;
				// CRITICAL (#220/#236): SWAT uses C# helmet5 + vest6 + conflict-free nvg1/balaclava
				if ( p.Armor.IsValid() )
				{
					p.Armor.Equip( "vest6" );
					p.Armor.Equip( "helmet5" );
					p.Armor.Equip( "headphones1" );
					p.Armor.Equip( Game.Random.Int( 0, 1 ) == 0 ? "nvg1" : "balaclava" );
				}
				// 5 squad roles by index: 0=TL, 1=Breacher, 2=Pointman, 3=Marksman, 4=Medic
				switch ( i % 5 )
				{
					case 0: p.Inventory.Give( Game.Random.Int( 0, 1 ) == 0 ? "weapon_m4a1" : "weapon_hk416", 3, equip: true ); break;
					case 1:
						p.Inventory.Give( Game.Random.Int( 0, 1 ) == 0 ? "weapon_remington870" : "weapon_m590a1", 3, equip: true );
						p.Inventory.Give( "weapon_ram", 0 );
						break;
					case 2: p.Inventory.Give( "weapon_mp5", 3, equip: true ); break;
					case 3: p.Inventory.Give( "weapon_sr25", 3, equip: true ); break;
					case 4:
						p.Organism.IsDoctor = true;
						p.Inventory.Give( "weapon_m4a1", 3, equip: true );
						p.Inventory.Give( "weapon_medkit_sh", 0 );
						p.Inventory.Give( "weapon_painkillers", 0 );
						p.Inventory.Give( "weapon_adrenaline", 0 );
						p.Inventory.Give( "weapon_needle", 0 );
						p.Inventory.Give( "weapon_bigbandage_sh", 0 );
						p.Inventory.Give( "weapon_bandage_sh", 0 );
						p.Inventory.Give( "weapon_mannitol", 0 );
						break;
				}
				p.Inventory.Give( "weapon_glock17", 3 );
				p.Inventory.Give( "weapon_melee", 0 );
				p.Inventory.Give( "weapon_handcuffs", 0 );
				p.Inventory.Give( "weapon_handcuffs_key", 0 );
				p.Inventory.Give( "weapon_hg_flashbang_tpik", 0 );
				p.Inventory.Give( "weapon_taser", 3 );
			}
			else
			{
				// Police
				p.Organism.RecoilMul = 0.8f;
				if ( p.Armor.IsValid() ) p.Armor.Equip( "vest2" );
				p.Inventory.Give( "weapon_glock17", 3, equip: true );
				p.Inventory.Give( "weapon_medkit_sh", 0 );
				p.Inventory.Give( "weapon_walkie_talkie", 0 );
				p.Inventory.Give( "weapon_naloxone", 0 );
				p.Inventory.Give( "weapon_painkillers", 0 );
				p.Inventory.Give( "weapon_handcuffs", 0 );
				p.Inventory.Give( "weapon_handcuffs_key", 0 );
				p.Inventory.Give( "weapon_hg_tonfa", 0 );
				p.Inventory.Give( "weapon_taser", 3 );
			}

			SelectBestSpawnSlot( p.Inventory );
			SendRoleIntro( p, pd );
			spawned++;
		}
		return spawned;
	}

	private void EndRoundByTimeout()
	{
		if ( ModeId == ZGameModeId.HomicideFear || (ModeId == ZGameModeId.Homicide && HomicideSubMode == ZHomicideSubMode.Fear) )
			ForceEndRound( "DAWN BROKE — SURVIVORS ESCAPED", ZTeam.Innocent );
		else if ( ModeId == ZGameModeId.Homicide )
			ForceEndRound( "TIME UP — INNOCENTS SURVIVED", ZTeam.Innocent );
		else if ( ModeId == ZGameModeId.CStrike )
			ForceEndRound( "TIME UP — COUNTER-TERRORISTS WIN", ZTeam.Police );
		else if ( ModeId == ZGameModeId.Pathowogen )
			ForceEndRound( "TIME UP — OUTBREAK CONTAINED", ZTeam.Innocent );
		else if ( ModeId == ZGameModeId.CrisisResponse )
			ForceEndRound( "TIME UP — SUSPECTS HELD OUT", ZTeam.Terrorist );
		else
			ForceEndRound( "TIME UP — DRAW", ZTeam.None );
	}
}
