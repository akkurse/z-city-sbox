namespace ZCity;

public static class ZConVars
{
	[ConVar( "hg_infstamina", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool InfStamina { get; set; } = false;

	[ConVar( "hg_fake_stamina", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool FakeStamina { get; set; } = true;

	[ConVar( "hg_hungersystem", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool HungerSystem { get; set; } = false;

	[ConVar( "hg_temperaturesystem", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool TemperatureSystem { get; set; } = true;

	[ConVar( "hg_slings", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool EnforceSlings { get; set; } = false;

	[ConVar( "hg_shoot_tinnitus", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool ShootTinnitus { get; set; } = false;

	[ConVar( "hg_ragdollcombat", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool RagdollCombat { get; set; } = false;

	[ConVar( "hg_phys_bullets", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool PhysBullets { get; set; } = false;

	[ConVar( "hg_lootprops_allmodes", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool LootPropsInAllModes { get; set; } = false;

	[ConVar( "hg_lagcomp_max", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float LagCompMax { get; set; } = 0.35f;

	[ConVar( "hg_lagcomp_interp", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float LagCompInterp { get; set; } = 0.08f;

	[ConVar( "hg_dmusic", ConVarFlags.Saved )]
	public static bool DynamicMusic { get; set; } = true;

	[ConVar( "hg_sandboxmusic", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool SandboxMusic { get; set; } = false;

	[ConVar( "hg_music_volume", ConVarFlags.Saved )]
	public static float MusicVolume { get; set; } = 0.45f;

	[ConVar( "hg_fov", ConVarFlags.Saved )]
	public static float Fov { get; set; } = 75f;

	[ConVar( "hg_gopro", ConVarFlags.Saved )]
	public static bool GoProMode { get; set; } = false;

	[ConVar( "hg_allow_gopro", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool AllowGoPro { get; set; } = true;

	[ConVar( "hg_gopro_x", ConVarFlags.Saved )] public static float GoProX { get; set; } = 0f;
	[ConVar( "hg_gopro_y", ConVarFlags.Saved )] public static float GoProY { get; set; } = 0f;
	[ConVar( "hg_gopro_z", ConVarFlags.Saved )] public static float GoProZ { get; set; } = 0f;

	[ConVar( "hg_coolcamera", ConVarFlags.Saved )]
	public static bool CoolCamera { get; set; } = false;

	[ConVar( "hg_coolcameralerpmult", ConVarFlags.Saved )]
	public static float CoolCameraLerpMult { get; set; } = 1f;

	[ConVar( "hg_leancam_mul", ConVarFlags.Saved )]
	public static int LeanCamMul { get; set; } = 7;

	[ConVar( "hg_realismcam", ConVarFlags.Saved )]
	public static bool RealismCam { get; set; } = false;

	[ConVar( "hg_thirdperson", ConVarFlags.Saved )]
	public static bool ThirdPerson { get; set; } = false;

	[ConVar( "hg_cshs_fake", ConVarFlags.Saved )]
	public static bool CshsFake { get; set; } = false;

	[ConVar( "hg_firstperson_death", ConVarFlags.Saved )]
	public static bool FirstPersonDeath { get; set; } = false;

	[ConVar( "hg_firstperson_ragdoll", ConVarFlags.Saved )]
	public static bool FirstPersonRagdoll { get; set; } = false;

	[ConVar( "hg_nofovzoom", ConVarFlags.Saved )]
	public static bool NoFovZoom { get; set; } = false;

	[ConVar( "hg_oldsights", ConVarFlags.Saved )]
	public static bool OldSights { get; set; } = false;

	[ConVar( "hg_zoomsensitivity", ConVarFlags.Saved )]
	public static float ZoomSensitivity { get; set; } = 1f;

	[ConVar( "hg_wepbase_postshake_mul", ConVarFlags.Saved )]
	public static float PostShakeMul { get; set; } = 0.02f;

	[ConVar( "hg_jump_gun_viewpunch", ConVarFlags.Saved )]
	public static bool JumpGunViewPunch { get; set; } = true;

	[ConVar( "hg_suppression_viewpunch", ConVarFlags.Saved )]
	public static bool SuppressionViewPunch { get; set; } = true;

	[ConVar( "hg_gunshotvolume", ConVarFlags.Saved )]
	public static float GunshotVolume { get; set; } = 1f;

	[ConVar( "hg_quietshots", ConVarFlags.Saved )]
	public static bool QuietShots { get; set; } = false;

	[ConVar( "hg_distortedsounds", ConVarFlags.Saved )]
	public static bool DistortedSounds { get; set; } = false;

	[ConVar( "hg_inertiaenabled", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool InertiaEnabled { get; set; } = false;

	[ConVar( "hg_inertiamul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float InertiaMul { get; set; } = 1f;

	[ConVar( "hg_movement_runspeed", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveRunSpeed { get; set; } = 280f;

	[ConVar( "hg_movement_walkspeed", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveWalkSpeed { get; set; } = 85f;

	[ConVar( "hg_movement_slowwalkspeed", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveSlowWalkSpeed { get; set; } = 40f;

	[ConVar( "hg_movement_crouchwalkspeed", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveCrouchWalkSpeed { get; set; } = 60f;

	[ConVar( "hg_movement_ladderclimbspeed", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveLadderClimbSpeed { get; set; } = 100f;

	[ConVar( "hg_movement_stamina_debuff", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveStaminaDebuff { get; set; } = 0.3f;

	[ConVar( "hg_movement_speed_gain_mul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveSpeedGainMul { get; set; } = 1f;

	[ConVar( "hg_movement_speed_lose_mul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveSpeedLoseMul { get; set; } = 1f;

	[ConVar( "hg_movement_weightmul_mul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float MoveWeightMul { get; set; } = 1f;

	[ConVar( "hg_divejump", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool DiveJump { get; set; } = false;

	[ConVar( "hg_fallonsideland", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool FallOnSideLand { get; set; } = false;

	[ConVar( "hg_falldamage_mul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float FallDamageMul { get; set; } = 1f;

	[ConVar( "hg_fall_safe_speed", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float FallSafeSpeed { get; set; } = 500f;

	[ConVar( "hg_shitty_fake", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool ShittyFake { get; set; } = true;

	[ConVar( "hg_aimtoshoot", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static int AimToShoot { get; set; } = 0;

	[ConVar( "hg_fullrealismmode", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool FullRealismMode { get; set; } = true;

	[ConVar( "hg_recoilmul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float RecoilMul { get; set; } = 1f;

	[ConVar( "hg_spreadmul", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float SpreadMul { get; set; } = 1f;

	[ConVar( "hg_gunbase_allow_jumpshoot", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool AllowJumpShoot { get; set; } = false;

	[ConVar( "hg_gunorigin_x", ConVarFlags.Saved )] public static float GunOriginX { get; set; } = 0f;
	[ConVar( "hg_gunorigin_y", ConVarFlags.Saved )] public static float GunOriginY { get; set; } = 0f;
	[ConVar( "hg_gunorigin_z", ConVarFlags.Saved )] public static float GunOriginZ { get; set; } = 0f;

	[ConVar( "hg_hints", ConVarFlags.Saved )]
	public static bool ShowHints { get; set; } = true;

	[ConVar( "hud_fastswitch", ConVarFlags.Saved )]
	public static bool FastSwitch { get; set; } = false;

	[ConVar( "hg_appearance_force_random", ConVarFlags.Saved )]
	public static bool AppearanceForceRandom { get; set; } = false;

	[ConVar( "hg_assist_dot", ConVarFlags.Saved )]
	public static bool AssistDot { get; set; } = false;

	/// <summary>
	/// Master server toggle allowing Host admin/sandbox controls (non-host clients are always blocked).
	/// Defaults to true so the server Host has full admin control; set 0 to disable even for Host.
	/// </summary>
	[ConVar( "zcity_admin_tools", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool AdminToolsEnabled { get; set; } = true;

	[ConVar( "zb_forcemode", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static string ForceMode { get; set; } = "random";

	[ConVar( "zb_auto_bots", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static int AutoBots { get; set; } = 6;

	[ConVar( "zb_bot_skill", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static float BotSkill { get; set; } = 1.0f;

	[ConVar( "zb_bot_chat", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static string BotChat { get; set; } = "ru";

	[ConVar( "zb_bot_sleep_empty", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool BotSleepEmpty { get; set; } = true;

	[ConVar( "zb_guilt_enabled", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool GuiltEnabled { get; set; } = true;

	[ConVar( "homicide_traitoramount", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static int TraitorAmount { get; set; } = 1;

	/// <summary>Comma/space/semicolon-separated SteamID64 list of dedicated server SuperAdmins (owners).</summary>
	[ConVar( "zcity_owners", ConVarFlags.Server )]
	public static string ServerOwners { get; set; } = "";

	/// <summary>Optional periodic chat broadcast message (e.g. Discord/rules). Empty = disabled.</summary>
	[ConVar( "zcity_broadcast_msg", ConVarFlags.Server )]
	public static string BroadcastMessage { get; set; } = "";

	/// <summary>Interval in seconds between periodic zcity_broadcast_msg announcements (minimum 30s).</summary>
	[ConVar( "zcity_broadcast_interval", ConVarFlags.Server )]
	public static float BroadcastInterval { get; set; } = 300f;

	/// <summary>Dedicated server lobby privacy: public, friends, or private.</summary>
	[ConVar( "zcity_privacy", ConVarFlags.Server )]
	public static string ServerPrivacy { get; set; } = "public";

	// Host / Admin-only 3D debug & manual spawn editor toggles (non-admins are strictly prevented from using them)
	public static bool DebugOrganHitboxes { get; set; } = false;
	public static bool DebugBallistics { get; set; } = false;
	public static bool DebugHealth { get; set; } = false;
	public static bool SpawnEditorEnabled { get; set; } = false;
	private static ZSpawnKind _spawnEditorKind = ZSpawnKind.Player;
	public static ZSpawnKind SpawnEditorKind
	{
		get => _spawnEditorKind;
		set => _spawnEditorKind = ZCustomSpawnStore.NormalizeEditorKind( value );
	}
	public static bool SpawnEditorFilterOnly { get; set; } = false;

	public static void SetSpawnEditorEnabled( bool enabled )
	{
		if ( enabled && !ZGameManager.IsAdminUiAllowed() )
		{
			SpawnEditorEnabled = false;
			return;
		}
		SpawnEditorEnabled = enabled;
	}

	[ConCmd( "noclip" )]
	public static void CmdNoclip()
	{
		if ( !ZGameManager.IsAdminUiAllowed() ) return;
		if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestToggleNoclipRpc();
	}

	[ConCmd( "spawns" )]
	public static void CmdSpawns()
	{
		if ( !ZGameManager.IsAdminUiAllowed() ) return;
		SetSpawnEditorEnabled( !SpawnEditorEnabled );
		ZNotify.PushSystemChatLocal( SpawnEditorEnabled
			? "Spawn Editor ON — [F6] Aim · [F7] Feet · [F8] Delete · [F9] Cycle Type · [P/F2] Noclip"
			: "Spawn Editor OFF", ZNotifyTone.Info );
	}

	public static void SetDebugOrganHitboxes( bool enabled )
	{
		if ( enabled && !ZGameManager.IsAdminUiAllowed() )
		{
			DebugOrganHitboxes = false;
			return;
		}
		DebugOrganHitboxes = enabled;
	}

	public static void SetDebugBallistics( bool enabled )
	{
		if ( enabled && !ZGameManager.IsAdminUiAllowed() )
		{
			DebugBallistics = false;
			return;
		}
		DebugBallistics = enabled;
		if ( !enabled ) ZHostDebugOverlay.ClearTraces();
		if ( !Networking.IsHost && ZGameManager.Current.IsValid() )
			ZGameManager.Current.RequestSetDebugBallisticsWatchRpc( enabled );
	}

	public static void SetDebugHealth( bool enabled )
	{
		if ( enabled && !ZGameManager.IsAdminUiAllowed() )
		{
			DebugHealth = false;
			return;
		}
		DebugHealth = enabled;
	}

	[ConCmd( "fake" )]
	public static void CmdFake() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestToggleFakeRpc(); }

	[ConCmd( "force_fake" )]
	public static void CmdForceFake( string target = "" )
	{
		if ( !AdminToolsEnabled || !Networking.IsHost )
		{
			Log.Warning( "force_fake: requires zcity_admin_tools 1 (host/admin only)." );
			return;
		}
		ZPlayer ply = null;
		if ( string.IsNullOrWhiteSpace( target ) )
		{
			ply = ZPlayer.Local;
		}
		else
		{
			string q = target.Trim();
			var all = ZPlayerData.All().Where( p => p.IsValid() && p.ActivePlayer.IsValid() ).ToList();
			if ( int.TryParse( q, out int idx ) && idx >= 1 && idx <= all.Count )
				ply = all[idx - 1].ActivePlayer;
			else
				ply = all.FirstOrDefault( p =>
					(p.DisplayName?.Contains( q, StringComparison.OrdinalIgnoreCase ) ?? false)
					|| (p.RpName?.Contains( q, StringComparison.OrdinalIgnoreCase ) ?? false) )?.ActivePlayer;
		}
		if ( !ply.IsValid() || !ply.Fake.IsValid() || ply.Organism is not { Alive: true } )
		{
			Log.Info( "force_fake: no living target player found." );
			return;
		}
		if ( ply.Fake.IsFaked ) ply.Fake.TryExitFake( forced: true );
		else ply.Fake.EnterFake( involuntary: true );
	}

	[ConCmd( "drop" )]
	public static void CmdDrop() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestDropRpc(); }

	[ConCmd( "hg_unload_ammo" )]
	public static void CmdUnload() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestUnloadRpc(); }

	[ConCmd( "hg_kick" )]
	public static void CmdKick() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestLegKickRpc(); }

	[ConCmd( "hg_rolldrum" )]
	public static void CmdRollDrum() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestRollRevolverDrumRpc(); }

	[ConCmd( "hg_fixdislocation" )]
	public static void CmdFixDislocation( int part = 1 ) { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestFixDislocationRpc( part ); }

	[ConCmd( "hg_enable_nvg" )]
	public static void CmdNvg() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestToggleNvgOrRadioRpc(); }

	[ConCmd( "hg_change_posture" )]
	public static void CmdChangePosture( int posture = -1 ) { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestChangePostureRpc( posture ); }

	[ConCmd( "hg_inspect" )]
	public static void CmdInspect() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestInspectRpc(); }

	[ConCmd( "hg_place_bipod" )]
	public static void CmdPlaceBipod() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestToggleBipodRpc(); }

	[ConCmd( "hg_zoom" )]
	public static void CmdZoom() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.ToggleZoom(); }

	[ConCmd( "zcity_mode" )]
	public static void CmdSetMode( string mode )
	{
		if ( !ZGameManager.IsAdminUiAllowed() ) return;
		if ( !string.IsNullOrWhiteSpace( mode ) && Enum.TryParse<ZGameModeId>( mode.Trim(), true, out var id ) )
		{
			if ( ZGameManager.Current.IsValid() )
				ZGameManager.Current.RequestSetModeRpc( (int)id, (int)ZGameManager.Current.HomicideSubMode, true );
		}
		else
		{
			Log.Info( $"Modes: {string.Join( ", ", Enum.GetNames<ZGameModeId>() )}" );
		}
	}

	[ConCmd( "zcity_submode" )]
	public static void CmdSetSubMode( string sub )
	{
		if ( !ZGameManager.IsAdminUiAllowed() ) return;
		if ( !string.IsNullOrWhiteSpace( sub ) && Enum.TryParse<ZHomicideSubMode>( sub.Trim(), true, out var s ) )
		{
			if ( ZGameManager.Current.IsValid() )
				ZGameManager.Current.RequestSetModeRpc( (int)ZGameModeId.Homicide, (int)s, true );
		}
		else
		{
			Log.Info( $"Submodes: {string.Join( ", ", Enum.GetNames<ZHomicideSubMode>() )}" );
		}
	}

	[ConCmd( "zcity_restart" )]
	public static void CmdRestart() { if ( ZGameManager.IsAdminUiAllowed() && ZGameManager.Current.IsValid() ) ZGameManager.Current.RequestRestartRoundRpc(); }

	[ConCmd( "zcity_addbot" )]
	public static void CmdAddBot( int count = 1 ) { if ( ZGameManager.IsAdminUiAllowed() && ZGameManager.Current.IsValid() ) ZGameManager.Current.RequestAddBotsRpc( Math.Clamp( count, 1, 16 ) ); }

	[ConCmd( "zcity_kickbots" )]
	public static void CmdKickBots() { if ( ZGameManager.IsAdminUiAllowed() && ZGameManager.Current.IsValid() ) ZGameManager.Current.RequestKickBotsRpc(); }

	[ConCmd( "zcity_give" )]
	public static void CmdGive( string weaponId )
	{
		if ( ZGameManager.IsAdminUiAllowed() && !string.IsNullOrWhiteSpace( weaponId ) && ZGameManager.Current.IsValid() )
			ZGameManager.Current.RequestAdminGiveRpc( weaponId.Trim() );
	}

	[ConCmd( "zcity_armor" )]
	public static void CmdArmor( string armorId )
	{
		if ( ZGameManager.IsAdminUiAllowed() && !string.IsNullOrWhiteSpace( armorId ) && ZGameManager.Current.IsValid() )
			ZGameManager.Current.RequestAdminArmorRpc( armorId.Trim() );
	}

	[ConCmd( "zcity_heal" )]
	public static void CmdHeal() { if ( ZGameManager.IsAdminUiAllowed() && ZGameManager.Current.IsValid() ) ZGameManager.Current.RequestAdminHealRpc(); }

	[ConCmd( "zcity_god" )]
	public static void CmdGod() { if ( AdminToolsEnabled && ZGameManager.Current.IsValid() ) ZGameManager.Current.RequestAdminGodRpc(); }

	[ConCmd( "kill" )]
	public static void CmdKill()
	{
		if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestKillSelfRpc();
	}

	[ConCmd( "zcity_kill" )]
	public static void CmdZCityKill()
	{
		if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestKillSelfRpc();
	}

	[ConCmd( "zcity_suicide" )]
	public static void CmdSuicide() { if ( ZPlayer.Local.IsValid() ) ZPlayer.Local.RequestSuicideRpc(); }

	[ConCmd( "zcity_debug_organs" )]
	public static void CmdDebugOrgans( int state = -1 )
	{
		if ( !ZGameManager.IsAdminUiAllowed() )
		{
			Log.Warning( "zcity_debug_organs: host/admin only." );
			return;
		}
		bool next = state < 0 ? !DebugOrganHitboxes : state != 0;
		SetDebugOrganHitboxes( next );
		Log.Info( $"zcity_debug_organs = {(DebugOrganHitboxes ? 1 : 0)}" );
	}

	[ConCmd( "hg_show_hitbox" )]
	public static void CmdShowHitbox( int state = -1 ) => CmdDebugOrgans( state );

	[ConCmd( "zcity_debug_ballistics" )]
	public static void CmdDebugBallistics( int state = -1 )
	{
		if ( !ZGameManager.IsAdminUiAllowed() )
		{
			Log.Warning( "zcity_debug_ballistics: host/admin only." );
			return;
		}
		bool next = state < 0 ? !DebugBallistics : state != 0;
		SetDebugBallistics( next );
		Log.Info( $"zcity_debug_ballistics = {(DebugBallistics ? 1 : 0)}" );
	}

	[ConCmd( "zcity_debug_clear" )]
	public static void CmdDebugClear()
	{
		if ( !ZGameManager.IsAdminUiAllowed() ) return;
		ZHostDebugOverlay.ClearTraces();
	}

	[ConCmd( "zcity_debug_health" )]
	public static void CmdDebugHealth( int state = -1 )
	{
		if ( !ZGameManager.IsAdminUiAllowed() )
		{
			Log.Warning( "zcity_debug_health: host/admin only." );
			return;
		}
		bool next = state < 0 ? !DebugHealth : state != 0;
		SetDebugHealth( next );
		Log.Info( $"zcity_debug_health = {(DebugHealth ? 1 : 0)}" );
	}

	[ConCmd( "zcity_admin" )]
	public static void CmdGrantAdmin( string target = "" )
	{
		if ( !ZGameManager.IsLocalSuperAdmin() || !ZGameManager.Current.IsValid() )
		{
			Log.Warning( "zcity_admin: host/owner superadmin only." );
			return;
		}
		if ( !TryResolveHumanSteamId( target, out ulong sid, out string name ) )
		{
			Log.Info( "Usage: zcity_admin <player_name | steamid64>" );
			return;
		}
		ZGameManager.Current.RequestSetAdminRpc( sid, true );
		Log.Info( $"Requested GRANT admin for {name} ({sid})." );
	}

	[ConCmd( "zcity_unadmin" )]
	public static void CmdRevokeAdmin( string target = "" )
	{
		if ( !ZGameManager.IsLocalSuperAdmin() || !ZGameManager.Current.IsValid() )
		{
			Log.Warning( "zcity_unadmin: host/owner superadmin only." );
			return;
		}
		if ( !TryResolveHumanSteamId( target, out ulong sid, out string name ) )
		{
			Log.Info( "Usage: zcity_unadmin <player_name | steamid64>" );
			return;
		}
		ZGameManager.Current.RequestSetAdminRpc( sid, false );
		Log.Info( $"Requested REVOKE admin for {name} ({sid})." );
	}

	[ConCmd( "zcity_owner" )]
	public static void CmdGrantOwner( string target = "" )
	{
		if ( !ZGameManager.IsLocalSuperAdmin() || !ZGameManager.Current.IsValid() )
		{
			Log.Warning( "zcity_owner: host/owner superadmin only." );
			return;
		}
		if ( !TryResolveHumanSteamId( target, out ulong sid, out string name ) )
		{
			Log.Info( "Usage: zcity_owner <player_name | steamid64>" );
			return;
		}
		ZGameManager.Current.RequestSetOwnerRpc( sid, true );
		Log.Info( $"Requested GRANT owner (superadmin) for {name} ({sid})." );
	}

	[ConCmd( "zcity_unowner" )]
	public static void CmdRevokeOwner( string target = "" )
	{
		if ( !ZGameManager.IsLocalSuperAdmin() || !ZGameManager.Current.IsValid() )
		{
			Log.Warning( "zcity_unowner: host/owner superadmin only." );
			return;
		}
		if ( !TryResolveHumanSteamId( target, out ulong sid, out string name ) )
		{
			Log.Info( "Usage: zcity_unowner <player_name | steamid64>" );
			return;
		}
		ZGameManager.Current.RequestSetOwnerRpc( sid, false );
		Log.Info( $"Requested REVOKE owner (superadmin) for {name} ({sid})." );
	}

	private static bool TryResolveHumanSteamId( string query, out ulong steamId, out string displayName )
	{
		steamId = 0;
		displayName = "";
		if ( string.IsNullOrWhiteSpace( query ) ) return false;
		string q = query.Trim();
		if ( ulong.TryParse( q, out ulong parsed ) && parsed > 100000UL )
		{
			steamId = parsed;
			var pdById = ZPlayerData.All().FirstOrDefault( p => !p.IsBot && p.SteamId == parsed );
			displayName = pdById?.DisplayName ?? parsed.ToString();
			return true;
		}
		var matched = ZPlayerData.All().FirstOrDefault( p => !p.IsBot && p.SteamId > 0
			&& ((p.DisplayName?.Contains( q, StringComparison.OrdinalIgnoreCase ) ?? false)
				|| (p.RpName?.Contains( q, StringComparison.OrdinalIgnoreCase ) ?? false)) );
		if ( matched.IsValid() && matched.SteamId > 0 )
		{
			steamId = matched.SteamId;
			displayName = matched.DisplayName ?? matched.SteamId.ToString();
			return true;
		}
		return false;
	}

	[ConCmd( "zcity_time" )]
	public static void CmdTime( string tod )
	{
		if ( !ZGameManager.IsAdminUiAllowed() ) return;
		if ( !string.IsNullOrWhiteSpace( tod ) && Enum.TryParse<ZTimeOfDay>( tod.Trim(), true, out var t ) )
		{
			if ( ZGameManager.Current.IsValid() )
				ZGameManager.Current.RequestSetTimeOfDayRpc( (int)t );
		}
		else
		{
			Log.Info( $"Times: {string.Join( ", ", Enum.GetNames<ZTimeOfDay>() )}" );
		}
	}

	[ConCmd( "zcity_setrole" )]
	public static void CmdSetRole( string role )
	{
		if ( !ZGameManager.IsAdminUiAllowed() ) return;
		if ( !string.IsNullOrWhiteSpace( role ) && Enum.TryParse<ZRole>( role.Trim(), true, out var r ) )
		{
			if ( ZGameManager.Current.IsValid() )
				ZGameManager.Current.RequestAdminSetRoleRpc( (int)r );
		}
		else
		{
			Log.Info( $"Roles: {string.Join( ", ", Enum.GetNames<ZRole>() )}" );
		}
	}

	[ConCmd( "hg_dmusic_skip" )]
	public static void CmdSkipMusic() => ZDynamicMusic.SkipTrack();

	[ConCmd( "rtv" )]
	public static void CmdRtv() { if ( ZGameManager.Current.IsValid() ) ZGameManager.Current.SendChatMessageRpc( "!rtv", false ); }

	[ConCmd( "forcertv" )]
	public static void CmdForceRtv() { if ( ZGameManager.IsAdminUiAllowed() && ZGameManager.Current.IsValid() ) ZGameManager.Current.RequestStartRtvRpc(); }

	[ConCmd( "changelevel" )]
	public static void CmdChangeLevel( string mapName ) => ExecuteAdminMapChangeCmd( mapName );

	[ConCmd( "zcity_map" )]
	public static void CmdZCityMap( string mapName ) => ExecuteAdminMapChangeCmd( mapName );

	[ConCmd( "zcity_respawn_lootprops" )]
	public static void CmdRespawnLootProps()
	{
		if ( !ZGameManager.IsAdminUiAllowed() || !ZGameManager.Current.IsValid() ) return;
		ZGameManager.Current.RequestRespawnLootPropsRpc();
	}

	private static void ExecuteAdminMapChangeCmd( string mapName )
	{
		if ( !ZGameManager.IsAdminUiAllowed() )
		{
			Log.Warning( "[Z-City] Only server admins can change the map." );
			return;
		}
		if ( string.IsNullOrWhiteSpace( mapName ) )
		{
			Log.Info( $"[Z-City] Usage: changelevel <workshopId | org.mapname | URL> (current: {ZGameManager.Current?.CurrentMapName ?? ZMapLoader.CurrentMapName})" );
			return;
		}
		if ( !ZGameManager.Current.IsValid() )
		{
			Log.Warning( "[Z-City] GameManager is not active." );
			return;
		}
		ZGameManager.Current.RequestLoadMapRpc( mapName.Trim() );
	}
}
