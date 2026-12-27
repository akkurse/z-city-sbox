using Sandbox.Movement;

namespace ZCity;

public sealed partial class ZPlayer
{
	private float _hostSpawnedAt;
	public static ZPlayer Spawn( Scene scene, ZPlayerData data, Transform transform, Connection owner )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;

		var go = new GameObject( false, $"ZPlayer_{data.DisplayName}" );
		go.Tags.Add( "player" );
		go.WorldTransform = transform.WithScale( 1f );

		var pc = go.AddComponent<PlayerController>();
		pc.BodyHeight = 72f;
		pc.DuckedHeight = 36f;
		pc.BodyRadius = 10f; // Exact Z-City hull ±10 (sh_utility.lua:297)
		pc.BodyMass = 85f;
		pc.EyeDistanceFromTop = 8f; // ViewOffset = 64
		pc.DuckedEyeDistanceFromTop = 0f; // ViewOffsetDucked = 38 (DuckedHeight 36 + clamped in GetHgEyePos)
		pc.DuckDuration = CrouchDuckDuration;
		pc.UnduckDuration = CrouchUnduckDuration;
		pc.WalkSpeed = 85f;
		pc.RunSpeed = 280f;
		pc.DuckedSpeed = 60f;
		pc.JumpSpeed = 200f;
		pc.RunByDefault = false;
		pc.AltMoveButton = "Run";
		pc.DuckButton = "Duck";
		pc.BrakePower = 1f;
		pc.AccelerationTime = 0.08f;
		pc.DeaccelerationTime = 0.05f;
		pc.AirFriction = 0f;
		pc.EnableJumpBoost = false; // Strip HL2 ABH boost (sh_inertia.lua:536)
		pc.CoyoteTime = 0f;
		pc.HoldToJump = false;
		pc.ReachLength = 85f;
		pc.ThirdPerson = false;
		pc.HideBodyInFirstPerson = true;
		pc.CastShadowsInFirstPerson = true;
		pc.UseCameraControls = false; // Handled by ZPlayer.Camera (OnPreRender)
		pc.UseInputControls = !data.IsBot;
		pc.UseLookControls = false; // Handled directly by ZPlayer.TickLocalLookInput
		pc.UseAnimatorControls = true;
		pc.EnableFootstepSounds = false; // Driven by sh_footsteps.lua in ZPlayer.Movement
		pc.EnablePressing = false;
		pc.ToggleCameraModeButton = "";
		pc.BodyCollisionTags ??= new TagSet();
		pc.BodyCollisionTags.Add( "playercontroller" );

		var walk = go.AddComponent<MoveModeWalk>();
		walk.StepUpHeight = 18f;
		walk.StepDownHeight = 18f;
		walk.GroundAngle = 45.57f; // Exact Source 1 walkable slope
		walk.Friction = 8f; // Stock GMod sv_friction (8)
		walk.StopSpeed = 10f; // Stock GMod sv_stopspeed (10) — prevents Friction*StopSpeed/Accel=80 HU/s stall on strafe/back/crouch/ADS!
		walk.GroundAcceleration = 10f; // Stock GMod sv_accelerate (10)
		walk.EnableAirStrafing = true;
		walk.AirSpeedCap = 30f;
		walk.EnableBunnyHopping = false;
		walk.BunnyHopRecoveryTime = 0.25f;
		walk.JumpMomentumRetention = 1f;
		go.AddComponent<MoveModeSwim>();
		go.AddComponent<MoveModeLadder>();

		var bodyGo = new GameObject( true, "Body" );
		bodyGo.Parent = go;
		bodyGo.Tags.Add( "playerbody" );
		var smr = bodyGo.AddComponent<SkinnedModelRenderer>();
		smr.Model = Model.Load( ZModels.Human );
		smr.UseAnimGraph = true;
		smr.CreateBoneObjects = true;
		smr.CreateAttachments = true;
		pc.Renderer = smr;

		var hb = bodyGo.AddComponent<ModelHitboxes>();
		hb.Renderer = smr;
		hb.Target = go;

		// Authentic GMod Z-City ValveBiped visual body (driven by human.vmdl AnimGraph via ZValveBipedRetarget).
		// Keep local-only (NetworkMode.Never) so each client loads mount://gmod models & materials locally
		// instead of receiving unresolvable source1/gmod/*.vmat_c replicated material overrides from the host.
		var gmodGo = new GameObject( true, "GModBody" );
		gmodGo.Parent = go;
		gmodGo.NetworkMode = NetworkMode.Never;
		gmodGo.Tags.Add( "playerbody" );
		var gmodSmr = gmodGo.AddComponent<SkinnedModelRenderer>();
		gmodSmr.UseAnimGraph = false;
		gmodSmr.CreateBoneObjects = false;
		gmodSmr.Enabled = false;

		var retarget = go.AddComponent<ZValveBipedRetarget>();
		retarget.Driver = smr;
		retarget.Target = gmodSmr;

		var zp = go.AddComponent<ZPlayer>();
		var org = go.AddComponent<ZOrganism>();
		var fake = go.AddComponent<ZFakeRagdoll>();
		var armor = go.AddComponent<ZArmorManager>();
		var inv = go.AddComponent<ZInventory>();
		var wep = go.AddComponent<ZWeaponController>();
		var voice = go.AddComponent<ZPlayerVoice>();
		// Voice emitter lives as a single persistent ZProximityVoice on ZPlayerData (never duplicated on ZPlayer,
		// because s&box VoiceChatSystem permanently binds LocalVoice to the first non-proxy Voice component!).

		var lightGo = new GameObject( true, "Flashlight" );
		lightGo.Parent = go;
		var spot = lightGo.AddComponent<SpotLight>();
		spot.Radius = 1100f;
		spot.ConeOuter = 38f;
		spot.ConeInner = 16f;
		spot.LightColor = new Color( 1f, 0.96f, 0.88f ) * 2.2f;
		spot.Shadows = false;
		spot.Enabled = false;

		if ( data.IsBot )
		{
			go.AddComponent<ZBotController>();
		}

		zp.Controller = pc;
		zp.BodyRenderer = smr;
		zp.GModBodyRenderer = gmodSmr;
		zp.Retarget = retarget;
		zp.Organism = org;
		zp.Fake = fake;
		zp.Armor = armor;
		zp.Inventory = inv;
		zp.Weapons = wep;
		zp.PlayerVoice = voice;
		zp.Flashlight = spot;
		zp.PlayerData = data;
		zp.IsBot = data.IsBot;
		zp.RoundSpawnPosition = transform.Position;
		zp.RpName = data.RpName;
		zp.OutfitId = data.OutfitId;
		// Populate authentic Z-City citizen appearance (randomized cleanly per bot if unset)
		if ( string.IsNullOrEmpty( data.CitizenModelKey ) )
		{
			string rpName = data.RpName ?? data.DisplayName ?? "p";
			string first = rpName.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault() ?? "";
			bool wantFemale = ZAppearanceDatabase.FemaleFirstNames.Contains( first, StringComparer.OrdinalIgnoreCase )
				|| first is "Elena" or "Anna" or "Maria" or "Katya" or "Olga" or "Sarah" or "Claire" or "Nina";
			var candidates = ZGModCatalog.CitizenModels.Where( c => c.IsFemale == wantFemale ).ToArray();
			if ( candidates.Length == 0 ) candidates = ZGModCatalog.CitizenModels;
			int seed = Math.Abs( rpName.GetHashCode() );
			var cit = candidates[seed % candidates.Length];
			data.CitizenModelKey = cit.Key;
			var pool = cit.IsFemale ? ZGModCatalog.ClothesKeysFemale : ZGModCatalog.ClothesKeysMale;
			data.JacketKey = pool[(seed / 3) % pool.Length];
			data.PantsKey = pool[(seed / 7) % pool.Length];
			data.BootsKey = "normal";
			data.FacemapIndex = seed % (cit.FaceCount + 1);
			data.GloveIndex = (seed % 5 == 0) ? ((seed / 11) % 11) : 0;
			(float r, float g, float b)[] botColors =
			[
				(0.72f, 0.14f, 0.14f), (0.88f, 0.88f, 0.86f), (0.24f, 0.25f, 0.28f),
				(0.32f, 0.44f, 0.24f), (0.18f, 0.34f, 0.64f), (0.22f, 0.62f, 0.72f),
				(0.82f, 0.56f, 0.16f), (0.70f, 0.60f, 0.42f), (0.16f, 0.44f, 0.30f),
				(0.54f, 0.28f, 0.70f)
			];
			var bc = botColors[(seed / 19) % botColors.Length];
			data.ColorR = bc.r;
			data.ColorG = bc.g;
			data.ColorB = bc.b;
			if ( data.IsBot && seed % 3 == 0 )
			{
				string[] botHats = [ "shapka ushanka", "cap gop", "gray beanie", "baseball cap", "gray cap", "fedora", "striped beanie", "white beanie" ];
				string pick = botHats[(seed / 13) % botHats.Length];
				if ( ZGModCatalog.Accessories.ContainsKey( pick ) ) data.HatAccessory = pick;
			}
			if ( data.IsBot && seed % 4 == 0 )
			{
				string[] botFace = [ "eyeglasses", "aviators", "bugeye sunglasses" ];
				string pick = botFace[(seed / 17) % botFace.Length];
				if ( ZGModCatalog.Accessories.ContainsKey( pick ) ) data.FaceAccessory = pick;
			}
		}
		zp.CitizenModelKey = data.CitizenModelKey;
		zp.JacketKey = string.IsNullOrEmpty( data.JacketKey ) ? "normal" : data.JacketKey;
		zp.PantsKey = string.IsNullOrEmpty( data.PantsKey ) ? "normal" : data.PantsKey;
		zp.BootsKey = string.IsNullOrEmpty( data.BootsKey ) ? "normal" : data.BootsKey;
		zp.FacemapIndex = data.FacemapIndex;
		zp.GloveIndex = data.GloveIndex;
		zp.HatAccessory = data.HatAccessory ?? "";
		zp.FaceAccessory = data.FaceAccessory ?? "";
		zp.BodyAccessory = data.BodyAccessory ?? "";
		zp.SlugcatVariant = data.SlugcatVariant;
		zp.PlayerClass = data.PlayerClass;
		zp.Role = data.Role;
		zp.Team = data.Team;
		zp.SyncedEyeAngles = transform.Rotation.Angles();

		org.ResetOrganism();
		inv.ResetWithHands();
		armor.ClearAll();

		go.Enabled = true;
		go.NetworkSpawn( data.IsBot ? Connection.Host : owner );
		data.ActivePlayer = zp;
		data.IsAlive = true;
		data.Guilt = 0f;

		zp.ApplyClass( data.PlayerClass, data.Profession );
		return zp;
	}

	public void ApplyClass( ZPlayerClassId classId, ZProfession prof )
	{
		if ( !Networking.IsHost ) return;
		PlayerClass = classId;
		var def = ZClassDatabase.Get( classId );
		if ( Organism.IsValid() )
		{
			Organism.MaxHealth = def.MaxHealth;
			Organism.Health = def.MaxHealth;
			Organism.Superfighter = def.Superfighter;
			Organism.CantCheckPulse = def.CantCheckPulse;
			Organism.NoFreeze = def.NoFreeze;
			Organism.StaminaExhaustMul = def.StaminaExhaustMul;
			Organism.IsDoctor = def.IsDoctor || prof is ZProfession.Doctor or ZProfession.Medic;
		}
		if ( classId != ZPlayerClassId.Default )
			OutfitId = def.OutfitId;
		else if ( prof == ZProfession.Doctor ) OutfitId = "cls_doctor";
		else if ( prof == ZProfession.Cook ) OutfitId = "cls_chef";

		foreach ( var a in def.DefaultArmor )
			Armor?.Equip( a, dropExisting: false );

		ClothingRevision++;
		RebuildClothing();
	}

	public void ConvertToInfected()
	{
		if ( !Networking.IsHost ) return;
		Role = ZRole.Infected;
		Team = ZTeam.Infected;
		if ( PlayerData.IsValid() )
		{
			PlayerData.Role = ZRole.Infected;
			PlayerData.Team = ZTeam.Infected;
			PlayerData.PlayerClass = ZPlayerClassId.Furry;
		}
		ApplyClass( ZPlayerClassId.Furry, ZProfession.Civilian );
		if ( Organism.IsValid() )
		{
			Organism.BloodType = ZBloodType.CNeg;
			Organism.Blood = 5000f;
			Organism.Pain = Organism.AvgPain = 0f;
		}
		// Furry infected use claws-only weapon_hands_sh (ZInventory rejects other weapons for Furry)
		Inventory?.ResetWithHands();
		Notify( "You have been assimilated! Hunt the remaining survivors.", ZNotifyTone.Traitor, 7f );
	}

	public void OnEnterOtrub()
	{
		FlashlightOn = false;
		Inventory?.DropActive( gentle: true );
		if ( IsLocalHuman ) ZNotify.Clear();
		else ClearNotificationsRpc();
	}

	public void OnWakeOtrub()
	{
		ZMath.PlaySound3D( ZSounds.Gasp, GetEyeTransform().Position, 0.8f );
	}

	public void HandleDeath( string cause, GameObject attacker, string weaponId, bool explodeHead )
	{
		if ( !Networking.IsHost ) return;
		var corpse = ZCorpse.SpawnFromPlayer( this, cause, explodeHead );
		Fake?.ForceDestroyRagdoll();

		if ( PlayerData.IsValid() )
		{
			PlayerData.IsAlive = false;
			PlayerData.Deaths++;
			PlayerData.LastDeathCause = cause;
			PlayerData.ActivePlayer = null;
		}

		ZGameManager.Current?.OnPlayerDied( this, attacker, weaponId, cause );

		if ( !IsBot && Network.Owner is not null )
		{
			var obs = new GameObject( true, $"Spectator_{RpName}" );
			obs.WorldTransform = GetEyeTransform();
			var spec = obs.AddComponent<ZSpectator>();
			if ( corpse.IsValid() )
			{
				spec.DeathCorpseId = corpse.GameObject.Id;
				spec.DeathCameraUntil = Time.Now + 5f;
				spec.DeathCameraDuration = 5f;
			}
			obs.NetworkSpawn( Network.Owner );
			ClearNotificationsRpc();
			PlayFlatlineRpc();
		}

		GameObject.Destroy();
	}

	private void Server_OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !Organism.IsValid() ) return;
		var bone = damage.Hitbox?.Bone?.Name ?? "spine_2";
		ZMath.BoneToHitGroupName( bone, out var hg );
		Organism.ApplyDamage( new ZDamageRequest
		{
			Amount = damage.Damage,
			Type = damage.Tags.Contains( "blast" ) ? ZDamageType.Blast : damage.Tags.Contains( "burn" ) ? ZDamageType.Burn : ZDamageType.Club,
			Position = damage.Position,
			Origin = damage.Origin,
			Direction = Vector3.Direction( damage.Origin, damage.Position ),
			Force = damage.Impulse ?? Vector3.Zero,
			BoneName = bone,
			HitGroup = hg,
			Attacker = damage.Attacker,
			Weapon = damage.Weapon
		} );
	}

	// ---- RPCs ----
	private void Server_RequestInfiltratorNeckSnap()
	{
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed || PlayerData?.TraitorSubRole != ZTraitorSubRole.Infiltrator ) return;
		var eye = GetEyeTransform();
		var tr = IgnoreSelf( Scene.Trace.Sphere( 8f, eye.Position, eye.Position + eye.Forward * 88f ) )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		var target = tr.GameObject?.GetComponentInParent<ZPlayer>() ?? tr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		if ( !target.IsValid() || target == this || target.Organism is not { Alive: true } ) return;
		bool fromBack = (target.Fake?.IsFaked ?? false) || Vector3.Dot( eye.Forward.WithZ( 0 ).Normal, target.SyncedEyeAngles.ToRotation().Forward.WithZ( 0 ).Normal ) > 0.2f;
		if ( !fromBack ) return;
		target.Organism.Spine3 = 1f;
		target.Organism.LastAttacker = GameObject;
		target.Organism.LastAttackerWeapon = "neck_snap";
		target.Organism.LastDeathCause = "Snapped cervical vertebrae";
		target.Organism.KillOrganism();
		PlayGlobalOrLocalSoundRpc( ZGModAssets.SndNeckSnap, tr.HitPosition, 0.9f );
		Notify( "Snapped their neck.", ZNotifyTone.Traitor, 2.5f );
	}

	private void Server_RequestInfiltratorDisguise()
	{
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed || PlayerData?.TraitorSubRole != ZTraitorSubRole.Infiltrator ) return;
		var eye = GetEyeTransform();
		var tr = IgnoreSelf( Scene.Trace.Sphere( 10f, eye.Position, eye.Position + eye.Forward * 110f ) )
			.WithoutTags( "player", "effect", "trigger", "pickup" ).Run();
		var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		if ( !corpse.IsValid() )
		{
			var corpses = ZCorpse.GetAllInScene( Scene );
			float bestDistSq = 105f * 105f;
			var fwdNorm = eye.Forward.Normal;
			for ( int i = 0; i < corpses.Count; i++ )
			{
				var c = corpses[i];
				if ( !c.IsValid() || c.HeadExploded ) continue;
				var center = c.GetCenter();
				float dSq = center.DistanceSquared( eye.Position );
				if ( dSq <= bestDistSq && Vector3.Dot( fwdNorm, (center - eye.Position).Normal ) > 0.45f )
				{
					bestDistSq = dSq;
					corpse = c;
				}
			}
		}
		if ( !corpse.IsValid() || corpse.HeadExploded )
		{
			// Fallback to mag-check when holding a firearm and not aiming at a corpse (Alt+R)
			if ( Inventory?.ActiveDef is { IsFirearm: true } )
				Weapons?.HostCheckMag();
			return;
		}

		(CitizenModelKey, corpse.CitizenModelKey) = (corpse.CitizenModelKey, CitizenModelKey);
		(JacketKey, corpse.JacketKey) = (corpse.JacketKey, JacketKey);
		(PantsKey, corpse.PantsKey) = (corpse.PantsKey, PantsKey);
		(BootsKey, corpse.BootsKey) = (corpse.BootsKey, BootsKey);
		(FacemapIndex, corpse.FacemapIndex) = (corpse.FacemapIndex, FacemapIndex);
		(GloveIndex, corpse.GloveIndex) = (corpse.GloveIndex, GloveIndex);
		(HatAccessory, corpse.HatAccessory) = (corpse.HatAccessory, HatAccessory);
		(FaceAccessory, corpse.FaceAccessory) = (corpse.FaceAccessory, FaceAccessory);
		(BodyAccessory, corpse.BodyAccessory) = (corpse.BodyAccessory, BodyAccessory);
		(RpName, corpse.RpName) = (corpse.RpName, RpName);
		corpse.AppearanceRevision++;
		corpse.RefreshAppearanceOnRenderer();
		ClothingRevision++;
		RebuildClothing();
		PlayGlobalOrLocalSoundRpc( ZGModAssets.SndDisguise, GetEyeTransform().Position, 0.85f );
		ChatNotice( $"Disguised as {RpName}.", ZNotifyTone.Traitor );
	}

	private void Server_RequestAssassinDisarm()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed || PlayerData?.TraitorSubRole != ZTraitorSubRole.Assassin ) return;
		var eye = GetEyeTransform();
		var tr = IgnoreSelf( Scene.Trace.Sphere( 8f, eye.Position, eye.Position + eye.Forward * 92f ) )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		var target = tr.GameObject?.GetComponentInParent<ZPlayer>();
		if ( !target.IsValid() || target == this || target.Organism is not { Alive: true } ) return;
		var item = target.Inventory?.ActiveItem;
		if ( item is null || item.WeaponId == "weapon_hands_sh" ) return;
		target.Inventory.RemoveItem( item );
		Inventory.Give( item.WeaponId, 0, equip: true, customItem: item );
		target.Organism.LightStunPlayer( 1.5f );
		target.Notify( "Someone wrenched your weapon away!", ZNotifyTone.Danger, 3f );
		ChatNotice( $"Disarmed {ZWeaponDatabase.Get( item.WeaponId )?.Name ?? item.WeaponId}!", ZNotifyTone.Traitor );
		PlayGlobalOrLocalSoundRpc( ZGModAssets.SndDisguise, target.GetEyeTransform().Position, 0.7f );
	}

	private void Server_RequestDoctorInspect()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub ) return;
		if ( !(Organism.IsDoctor || PlayerData?.Profession is ZProfession.Doctor or ZProfession.Medic) ) return;
		var eye = GetEyeTransform();
		var tr = IgnoreSelf( Scene.Trace.Sphere( 8f, eye.Position, eye.Position + eye.Forward * 100f ) )
			.WithoutTags( "effect", "trigger", "pickup" ).Run();
		var target = tr.GameObject?.GetComponentInParent<ZPlayer>() ?? tr.GameObject?.GetComponentInParent<ZRagdollBridge>()?.OwnerPlayer;
		if ( target.IsValid() && target != this && target.Organism.IsValid() )
		{
			ChatNotice( target.Organism.GetDoctorReport( target.RpName ), ZNotifyTone.Info );
			return;
		}
		var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		if ( corpse.IsValid() )
			ChatNotice( $"[MD] {corpse.RpName}: {corpse.GetForensicText()} Cause: {corpse.DeathCause}", ZNotifyTone.Info );
	}

	private void Server_RequestEngineerCraft( int kind )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || PlayerData?.Profession != ZProfession.Engineer ) return;
		if ( kind == 0 )
		{
			var pipe = Inventory.Items.FirstOrDefault( i => i.WeaponId is "weapon_leadpipe" or "weapon_hammer" );
			if ( pipe is null ) { ChatNotice( "Need a lead pipe or hammer to craft a pipebomb.", ZNotifyTone.Warn ); return; }
			Inventory.RemoveItem( pipe );
			Inventory.Give( "weapon_hg_pipebomb_tpik", 0, equip: true );
			ChatNotice( "Crafted an improvised pipebomb!", ZNotifyTone.Good );
			PlayGlobalOrLocalSoundRpc( ZGModAssets.SndApplyIron, GetEyeTransform().Position, 0.7f );
		}
		else if ( kind == 1 )
		{
			var rag = Inventory.Items.FirstOrDefault( i => i.WeaponId is "weapon_bandage_sh" or "weapon_bigbandage_sh" );
			if ( rag is null ) { ChatNotice( "Need a bandage/rag to craft a molotov.", ZNotifyTone.Warn ); return; }
			bool nearFuel = false;
			foreach ( var g in ZGasLeak.All )
			{
				if ( g.IsValid() && g.Scene == Scene && g.WorldPosition.DistanceSquared( WorldPosition ) < 180f * 180f )
				{
					nearFuel = true;
					break;
				}
			}
			if ( !nearFuel )
			{
				foreach ( var e in ZExplosiveProp.All )
				{
					if ( e.IsValid() && e.Scene == Scene && e.WorldPosition.DistanceSquared( WorldPosition ) < 180f * 180f )
					{
						nearFuel = true;
						break;
					}
				}
			}
			if ( !nearFuel ) { ChatNotice( "Stand near a fuel barrel or gas leak to craft a molotov.", ZNotifyTone.Warn ); return; }
			Inventory.RemoveItem( rag );
			Inventory.Give( "weapon_hg_molotov_tpik", 0, equip: true );
			ChatNotice( "Crafted a Molotov cocktail!", ZNotifyTone.Good );
			PlayGlobalOrLocalSoundRpc( ZGModAssets.SndApplyIron, GetEyeTransform().Position, 0.7f );
		}
	}

	private void Server_RequestPlayPhrase()
	{
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub ) return;
		var pos = GetEyeTransform().Position;
		if ( PlayerClass == ZPlayerClassId.Slugcat )
		{
			PlaySlugcatWawRpc( pos );
			return;
		}
		string[] phrases = Organism.Pain > 60f || Organism.BrainNorm > 0.2f
			? [ "Aghh... help!", "It hurts...", "Somebody... please!", "Can't breathe..." ]
			: [ "Stay back.", "Everyone calm down.", "Did you hear that?", "Check the corners.", "Who's there?", "I'm unarmed." ];
		string line = Game.Random.FromArray( phrases );
		PlayGestureFoleyRpc( pos );
		ZGameManager.Current?.BroadcastLocalPhrase( this, line );
	}

	private void Server_RequestDoGesture( string gesture )
	{
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || string.IsNullOrWhiteSpace( gesture ) ) return;
		PlayGestureFoleyRpc( GetEyeTransform().Position );
		string key = gesture.Trim().ToLowerInvariant();
		string seq = key switch
		{
			"wave" => "gesture_wave",
			"salute" => "gesture_salute",
			"halt" => "gesture_signal_halt",
			"forward" or "point" => "gesture_signal_forward",
			"group" => "gesture_signal_group",
			"thumb_up" or "agree" => "gesture_agree",
			"disagree" => "gesture_disagree",
			"becon" or "beckon" => "gesture_becon",
			"bow" => "gesture_bow",
			"surrender" or "cower" => "idle_all_cower",
			"drop" => "gesture_item_drop",
			_ => null
		};
		if ( !string.IsNullOrEmpty( seq ) )
			BroadcastGestureAnimRpc( seq );
		string label = key switch
		{
			"wave" => "waves",
			"salute" => "salutes",
			"point" or "forward" => "points ahead",
			"thumb_up" or "agree" => "gives a thumbs up",
			"disagree" => "shakes head",
			"halt" => "signals halt",
			"group" => "motions to group up",
			"becon" or "beckon" => "beckons over",
			"bow" => "bows",
			"surrender" or "cower" => "raises hands in surrender",
			_ => $"gestures ({gesture})"
		};
		ZGameManager.Current?.BroadcastLocalPhrase( this, $"*{label}*" );
	}
	private void Server_RequestLeanFoley( bool leaningIn )
	{
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub ) return;
		BroadcastLeanFoleyRpc( leaningIn, Armor?.Torso is not null );
	}
	private void Server_SendLean( float lean )
	{
		float clamped = Math.Clamp( lean, -1.3f, 1.3f );
		// Exact symmetric lean stamina drain when leaning further out left or right (sh_anim.lua:363-379)
		float curAbs = MathF.Abs( MathF.Round( clamped, 2 ) );
		if ( Organism.IsValid() && Organism.Alive && !(Fake?.IsFaked ?? false) && !ZConVars.InfStamina && curAbs > _prevLeanForStam && curAbs > 0.1f )
			Organism.StaminaSubAdd += 0.85f * MathF.Max( Organism.Stamina / 180f, 0.85f ) * 0.5f;
		_prevLeanForStam = curAbs;
		LeanAmount = clamped;
	}
	// Applies the click-time eye angles attached to a shot request so ballistics use the exact client aim
	// even if the latest input packet was throttled or arrived in a different order.
	public void Server_ApplyReportedEyeAngles( Angles eye )
	{
		if ( !IsFiniteAngles( eye ) ) return;
		float limit = Fake?.IsFaked == true ? 90f : 89f;
		eye.pitch = Math.Clamp( eye.pitch, -limit, limit );
		SyncedEyeAngles = eye;
	}

	// Applies shot-time eye/lean/crouch state attached to a firearm shot RPC so server-side barrel
	// recomputation and anti-wall-clip tracing match the exact frame the client fired.
	public void Server_ApplyShotViewState( Angles eye, float lean, bool crouch )
	{
		if ( !Networking.IsHost || IsBot ) return;
		Server_ApplyReportedEyeAngles( eye );
		if ( float.IsFinite( lean ) )
			Server_SendLean( lean );
		if ( !IsLocalHuman )
		{
			_hasClientLocoReport = true;
			_clientReportedDucking = crouch;
			if ( Fake?.IsFaked != true )
				IsCrouching = crouch;
		}
	}

	private void Server_SendLookAway( float x, float y )
	{
		SyncedLookX = Math.Clamp( x, -55f, 55f );
		SyncedLookY = Math.Clamp( y, -45f, 45f );
	}

	private static bool IsFiniteVector( Vector3 v )
		=> float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

	// Unified client input packet handler: one RPC replaces 4 separate RPC channels + 10 synced fields per player.
	private void Server_ApplyClientInputPacket( int seq, Angles eye, float lean, float lookX, float lookY, Vector3 move, Vector3 vel, uint buttons, bool duck, bool onGround, bool swimming, bool climbing, float landFallSpeed, bool leanFoley, bool leanFoleyDir )
	{
		if ( !Networking.IsHost || IsBot ) return;
		if ( Rpc.Caller is not null && Network.Owner is not null && Rpc.Caller != Network.Owner ) return;

		if ( float.IsFinite( lean ) ) Server_SendLean( lean );
		if ( float.IsFinite( lookX ) && float.IsFinite( lookY ) ) Server_SendLookAway( lookX, lookY );
		if ( leanFoley ) Server_RequestLeanFoley( leanFoleyDir );
		Server_ApplyReportedEyeAngles( eye );
		if ( IsLocalHuman ) return;

		if ( !IsFiniteVector( move ) ) move = Vector3.Zero;
		if ( move.LengthSquared > 4f ) move = move.Normal * 2f;
		NetInputMove = move;
		NetInputButtons = buttons;
		if ( IsFiniteVector( vel ) && vel.LengthSquared <= 6000f * 6000f )
			SyncedVelocity = vel;
		Server_SyncClientLocomotionState( duck, onGround, swimming, climbing, landFallSpeed );
	}
	private void Server_RequestChangePosture( int posture ) { if ( Organism is { Alive: true, Otrub: false } ) Weapons?.HostChangePosture( posture ); }
	private void Server_RequestInspect() { if ( Organism is { Alive: true, Otrub: false } ) Weapons?.HostInspect(); }
	private void Server_RequestToggleBipod() { if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Weapons?.HostToggleBipod(); }
	private void Server_RequestAdjustCarryDist( float delta ) { if ( Organism is { Alive: true, Otrub: false } ) Weapons?.HostAdjustCarryDist( delta ); }
	private void Server_ApplySavedAppearance( string modelKey, string jacket, string pants, string boots, int facemap, int gloves, string hat, string face, string body, string rpName )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( ZConVars.AppearanceForceRandom ) return;

		var cit = ZGModCatalog.FindCitizen( !string.IsNullOrEmpty( modelKey ) ? modelKey : CitizenModelKey );
		string cleanModel = cit.Key;
		string cleanJacket = string.IsNullOrEmpty( jacket ) ? "normal" : jacket;
		string cleanPants = string.IsNullOrEmpty( pants ) ? "normal" : pants;
		string cleanBoots = string.IsNullOrEmpty( boots ) ? "normal" : boots;
		if ( cit.IsFemale )
		{
			if ( string.Equals( cleanJacket, "worker", StringComparison.OrdinalIgnoreCase ) ) cleanJacket = "normal";
			if ( string.Equals( cleanPants, "worker", StringComparison.OrdinalIgnoreCase ) ) cleanPants = "normal";
		}
		int cleanFace = Math.Clamp( facemap, 0, Math.Max( cit.FaceCount, 0 ) );
		int cleanGloves = Math.Clamp( gloves, 0, 10 );
		string cleanHat = SanitizeAccessoryId( hat );
		string cleanFaceAcc = SanitizeAccessoryId( face );
		string cleanBodyAcc = SanitizeAccessoryId( body );
		string cleanRp = SanitizeRpName( rpName, cit.IsFemale );
		string mappedOutfit = MapJacketToOutfitId( cleanJacket );

		if ( PlayerData.IsValid() )
		{
			PlayerData.CitizenModelKey = cleanModel;
			PlayerData.JacketKey = cleanJacket;
			PlayerData.PantsKey = cleanPants;
			PlayerData.BootsKey = cleanBoots;
			PlayerData.FacemapIndex = cleanFace;
			PlayerData.GloveIndex = cleanGloves;
			PlayerData.HatAccessory = cleanHat;
			PlayerData.FaceAccessory = cleanFaceAcc;
			PlayerData.BodyAccessory = cleanBodyAcc;
			PlayerData.PreferredRpName = cleanRp;
			PlayerData.RpName = cleanRp;
			if ( string.IsNullOrEmpty( PlayerData.OutfitId ) || PlayerData.OutfitId.StartsWith( "civ_", StringComparison.Ordinal ) )
				PlayerData.OutfitId = mappedOutfit;
		}

		// Prevent mid-round identity morphing during active secret-identity rounds (allow initial 3s spawn sync)
		var gm = ZGameManager.Current;
		bool blockLiveMorph = !IsBot && _hostSpawnedAt > 0f && Time.Now - _hostSpawnedAt > 3f
			&& gm is { State: ZRoundState.Active, ModeId: ZGameModeId.Homicide or ZGameModeId.HomicideFear or ZGameModeId.Pathowogen };
		if ( blockLiveMorph )
		{
			ChatNotice( "Appearance saved — will apply next round.", ZNotifyTone.Info );
			return;
		}

		CitizenModelKey = cleanModel;
		JacketKey = cleanJacket;
		PantsKey = cleanPants;
		BootsKey = cleanBoots;
		FacemapIndex = cleanFace;
		GloveIndex = cleanGloves;
		HatAccessory = cleanHat;
		FaceAccessory = cleanFaceAcc;
		BodyAccessory = cleanBodyAcc;
		RpName = cleanRp;
		if ( PlayerClass == ZPlayerClassId.Default && (string.IsNullOrEmpty( OutfitId ) || OutfitId.StartsWith( "civ_", StringComparison.Ordinal )) )
			OutfitId = mappedOutfit;
		ClothingRevision++;
		RebuildClothing();
	}

	private void Server_ApplySavedColor( float r, float g, float b )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !PlayerData.IsValid() ) return;
		PlayerData.SetPlayerColor( r, g, b );
		ClothingRevision++;
		RebuildClothing();
	}

	private void Server_RequestEquipAttachment( string attId )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed || !Inventory.IsValid() ) return;
		switch ( attId )
		{
			case "clear_sight": Inventory.UnmountAttachment( "sight" ); break;
			case "clear_barrel": Inventory.UnmountAttachment( "barrel" ); break;
			case "clear_grip": Inventory.UnmountAttachment( "grip" ); break;
			case "clear_laser": Inventory.UnmountAttachment( "underbarrel" ); break;
			case "clear_magwell": Inventory.UnmountAttachment( "magwell" ); break;
			default:
				if ( !(ZGameManager.Current?.IsAdminCaller() ?? false) )
				{
					ChatNotice( "Free attachment mounting is restricted to Admin.", ZNotifyTone.Warn );
					return;
				}
				Inventory.MountAttachment( attId );
				break;
		}
	}
	private void Server_RequestToggleFake()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive ) return;
		Fake?.ToggleFake( false );
	}
	private void Server_RequestDrop() { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Inventory?.DropActive(); }
	private void Server_RequestUnload() { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Inventory?.UnloadActive(); }
	private void Server_RequestToggleFlashlight()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed ) return;
		// Rail-mounted weapon flashlight takes priority over handheld flashlight (works on 2H guns & broadcasts fireselect click)
		if ( Inventory?.ActiveWeaponHasFlashlight() == true )
		{
			Inventory.ToggleWeaponFlashlight();
			return;
		}
		if ( Organism.LArmAmputated || (Fake?.IsFaked ?? false) || PlayerClass is ZPlayerClassId.Combine or ZPlayerClassId.Furry ) return;
		if ( Inventory?.CanUseHandheldFlashlight() != true ) return;
		FlashlightOn = !FlashlightOn;
		PlayFlashlightClickRpc( GetEyeTransform().Position );
	}
	private void Server_RequestToggleNvgOrRadio()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub ) return;
		// Holding walkie-talkie takes priority over NVG toggle (sh_equipment / weapon_walkie_talkie.lua)
		bool holdingWalkie = Inventory?.ActiveWeaponId == "weapon_walkie_talkie";
		if ( !holdingWalkie && Armor?.HasNvg == true )
		{
			Armor.ToggleNvg();
		}
		else if ( PlayerData.IsValid() )
		{
			PlayerData.RadioEnabled = !PlayerData.RadioEnabled;
			ChatNotice( PlayerData.RadioEnabled ? $"Walkie-talkie ON ({PlayerData.RadioMhz:F1} MHz)" : "Walkie-talkie OFF", ZNotifyTone.Info );
		}
	}
	private void Server_RequestCycleFireMode() { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Weapons?.HostCycleFireMode(); }
	private void Server_RequestCheckMag() { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Weapons?.HostCheckMag(); }
	private void Server_RequestReloadOrCycle() { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Weapons?.HostReloadOrCycle(); }
	private void Server_RequestSelectSlot( int slot ) { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false } ) Inventory?.SelectSlot( slot ); }
	private void Server_RequestSelectIndex( int idx ) { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false } ) Inventory?.SelectIndex( idx ); }
	private void Server_RequestCycleSlot( int dir ) { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false } ) Inventory?.CycleSlot( dir ); }
	private void Server_RequestDropArmor( int slot ) { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Armor?.DropSlot( (ZArmorSlot)slot ); }
	private void Server_RequestDropAmmo( string ammoType, int count )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( Time.Now < _nextDropAmmoTime || !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed || !Inventory.IsValid() ) return;
		if ( string.IsNullOrEmpty( ammoType ) || count <= 0 ) return;
		int taken = Inventory.TakeAmmo( ammoType, count );
		if ( taken <= 0 ) return;
		_nextDropAmmoTime = Time.Now + 0.5f;
		var eye = GetEyeTransform();
		var dropTarget = eye.Position + eye.Forward * 22f;
		var dropTr = IgnoreSelf( Scene.Trace.Ray( eye.Position, dropTarget ) )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		var dropPos = dropTr.Hit ? dropTr.HitPosition + dropTr.Normal * 6f : dropTarget;
		ZWorldPickup.SpawnAmmo( Scene, ammoType, taken, dropPos, eye.Forward * 120f + Vector3.Up * 35f );
		PlayGlobalOrLocalSoundRpc( "mount://gmod/sound/snd_jack_hmcd_ammobox.wav.vsnd", eye.Position, 0.65f );
		ChatNotice( $"Dropped {ammoType} x{taken}.", ZNotifyTone.Neutral );
	}
	private void Server_RequestDropVirtualEquip( string id )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed || !Inventory.IsValid() || string.IsNullOrWhiteSpace( id ) ) return;
		string key = id.Trim().ToLowerInvariant();
		string dropped = null;
		if ( key == "flashlight" && Inventory.HasFlashlight )
		{
			Inventory.HasFlashlight = false;
			FlashlightOn = false;
			dropped = "Flashlight";
		}
		else if ( key == "sling" && Inventory.HasSling )
		{
			Inventory.HasSling = false;
			dropped = "Weapon Sling";
		}
		else if ( key is "brass_knuckles" or "knuckles" && Inventory.HasBrassKnuckles )
		{
			Inventory.HasBrassKnuckles = false;
			dropped = "Brass Knuckles";
		}
		if ( dropped is null ) return;
		Inventory.PushSync();
		PlayGestureFoleyRpc( GetEyeTransform().Position );
		ChatNotice( $"Dropped {dropped}.", ZNotifyTone.Neutral );
	}
	private void Server_RequestFixDislocation( int part )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub ) return;
		string msg = null;
		if ( Organism.TryFixDislocation( (ZDislocationPart)part, this, out msg ) )
			Notify( msg, ZNotifyTone.Good, 3.5f );
		else if ( !string.IsNullOrEmpty( msg ) )
			Notify( msg, ZNotifyTone.Warn, 3.5f );
	}
	private void Server_RequestCheckSelf()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( Organism.IsValid() && Organism.Alive && !Organism.Otrub )
			ChatNotice( Organism.BuildForensicReport(), ZNotifyTone.Info );
	}
	private void Server_RequestDropItemIndex( int index ) { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Inventory?.DropIndex( index ); }
	private void Server_RequestUnloadItemIndex( int index ) { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; if ( Organism is { Alive: true, Otrub: false, Handcuffed: false } ) Inventory?.UnloadIndex( index ); }
	private void Server_RequestToggleAttachment( int slot )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed || !Inventory.IsValid() ) return;
		Inventory.ToggleAttachment( slot );
	}
	private void Server_RequestKillSelf()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive ) return;
		Organism.LastDeathCause = Organism.Otrub ? "Succumbed while unconscious (kill)" : "Self-inflicted (kill)";
		Organism.KillOrganism( explodeHead: false );
	}
	private void Server_RequestSuicide()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive ) return;
		if ( Organism.Otrub )
		{
			RequestKillSelfRpc();
			return;
		}
		if ( !Organism.Handcuffed ) Weapons?.HostToggleSuicide();
	}
	private void Server_RequestSelfHealWithItem( int itemIndex )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Inventory.IsValid() || !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed ) return;
		if ( itemIndex < 0 || itemIndex >= Inventory.Items.Count ) return;
		var item = Inventory.Items[itemIndex];
		if ( Organism.ApplyMedicalItem( item, this, out var msg ) )
		{
			var itemDef = ZWeaponDatabase.Get( item.WeaponId );
			ChatNotice( msg, ZNotifyTone.Good );
			if ( item.IsDepletedMedicine() ) Inventory.RemoveItem( item );
			else Inventory.PushSync();
			if ( itemDef?.Category != ZWeaponCategory.Medicine )
				Inventory.SelectHands();
		}
		else if ( !string.IsNullOrEmpty( msg ) ) ChatNotice( msg, ZNotifyTone.Neutral );
	}
	private void Server_RequestRollRevolverDrum()
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( Time.Now < _nextDrumSpinTime || !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed ) return;
		var item = Inventory?.ActiveItem;
		if ( item?.Drum is null ) return;
		_nextDrumSpinTime = Time.Now + 0.5f;
		int shift = Game.Random.Int( 1, 6 );
		var next = new int[6];
		for ( int i = 0; i < 6; i++ ) next[i] = item.Drum[(i + shift) % 6];
		item.Drum = next;
		item.DrumRolled = true;
		if ( Weapons.IsValid() ) Weapons.DrumRollCounter++;
		PlayGlobalOrLocalSoundRpc( "mount://gmod/sound/weapons/357/357_spin1.wav.vsnd", GetEyeTransform().Position, 0.72f );
		Notify( "Spun the cylinder...", ZNotifyTone.Neutral, 2.5f );
		Inventory.PushSync();
	}
	private void Server_RequestSetRadioChannel( int tenths )
	{
		if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || !PlayerData.IsValid() ) return;
		PlayerData.RadioChannelTenths = Math.Clamp( tenths, 875, 1080 );
		ChatNotice( $"Radio tuned to {PlayerData.RadioMhz:F1} MHz", ZNotifyTone.Info );
	}
	private void Server_RequestForgiveTk() { if ( !IsBot && Rpc.Caller is not null && Rpc.Caller != Network.Owner ) return; ZGameManager.Current?.ForgiveTeamkill( PlayerData ); }

	private void Server_RequestLegKick()
	{
		if ( Time.Now < _nextKickTime || !Organism.IsValid() || !Organism.Alive || Organism.Otrub || (Fake?.IsFaked ?? false) ) return;
		if ( IsFrozen || ZGameManager.Current?.IsPlayersFrozen == true || Organism.RLegAmputated || IsSprintingInput ) return;
		if ( !(Controller?.IsOnGround ?? false) ) return;

		bool isCrouch = IsCrouching || (Controller?.IsDucking ?? false);
		float pitch = SyncedEyeAngles.pitch;
		bool curbstomp = !isCrouch && pitch > 60f;
		float speedMul = Math.Clamp( 2f - Organism.Stamina / Math.Max( Organism.StaminaMax, 1f ), 1f, 2f );
		LegKickUntil = _nextKickTime = Time.Now + 1.2f * speedMul;

		// Exact sv_legkick.lua:23-24 pitch tiers (matching baked models_akick_kick_anim_{m,f}.zanim sequence names)
		string kickSeq = isCrouch
			? "kick_pistol_crouch"
			: (curbstomp ? "curbstomp" : (pitch > 35f ? "kick_pistol_25" : (pitch > 20f ? "kick_pistol_45" : "kick_pistol")));
		BroadcastKickAnimRpc( kickSeq, speedMul );
		BroadcastKickSoundRpc( 0, GetEyeTransform().Position );
		if ( !ZConVars.InfStamina )
			Organism.StaminaSubAdd += (curbstomp ? 12f : 20f) / (Organism.Superfighter ? 2f : 1f);

		_kickActive = true;
		_kickStartTime = Time.Now;
		_kickSpeedMul = speedMul;
		_kickStage = 0;
		_kickCurbstomp = curbstomp;
		_kickWasCrouched = isCrouch;
	}

	/// <summary>Exact 3-stage sv_legkick.lua callbacks at cycle 0.12 (recoil), 0.21 (viewpunch/pushback), 0.33 (impact).</summary>
	private void TickHostLegKick()
	{
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || (Fake?.IsFaked ?? false) || !(Controller?.IsOnGround ?? false) )
		{
			_kickActive = false;
			return;
		}
		float cycle = (Time.Now - _kickStartTime) / MathF.Max( 1.5f * _kickSpeedMul, 0.1f );
		var fwd2D = Rotation.FromYaw( SyncedEyeAngles.yaw ).Forward;
		var center = WorldPosition + Vector3.Up * (IsCrouching ? 18f : 36f);

		if ( _kickStage == 0 && cycle >= 0.12f )
		{
			_kickStage = 1;
			var tr1 = IgnoreSelf( Scene.Trace.Ray( center, center + fwd2D * 32f ) )
				.WithoutTags( "effect", "trigger", "pickup" ).Run();
			if ( tr1.Hit && Controller?.Body.IsValid() == true )
				Controller.Body.Velocity += fwd2D * -300f;
		}
		if ( _kickStage == 1 && cycle >= 0.21f )
		{
			_kickStage = 2;
			bool highPitch = SyncedEyeAngles.pitch > 55f && !IsCrouching;
			AddCameraPunchRpc( highPitch ? new Angles( 2f, -1f, 1f ) : new Angles( -2f, 1f, -1f ) );
			if ( !highPitch )
			{
				var tr2 = IgnoreSelf( Scene.Trace.Ray( center, center + fwd2D * 72f ) )
					.WithoutTags( "effect", "trigger", "pickup" ).Run();
				if ( tr2.Hit && Controller?.Body.IsValid() == true )
					Controller.Body.Velocity += fwd2D * -150f;
			}
		}
		if ( _kickStage == 2 && cycle >= 0.33f )
		{
			_kickStage = 3;
			_kickActive = false;
			var eye = GetEyeTransform();
			BroadcastKickSoundRpc( 1, eye.Position );
			if ( Organism.RLeg >= 1f || Organism.RLegDislocation )
				Organism.PainAdd += 20f;

			bool inDuck = IsCrouching || (Controller?.IsDucking ?? false);
			var kickAng = SyncedEyeAngles;
			kickAng.pitch = inDuck ? 0f : MathF.Max( kickAng.pitch, 10f );
			var dir = kickAng.ToRotation().Forward;
			var traceStart = inDuck ? (WorldPosition + Vector3.Up * 13f) : eye.Position;
			var tr = IgnoreSelf( Scene.Trace.Box( new BBox( new Vector3( -5f, -5f, -5f ), new Vector3( 5f, 5f, 5f ) ), traceStart, traceStart + dir * 82f ) )
				.WithoutTags( "effect", "trigger" ).Run();
			if ( !tr.Hit ) return;

			if ( Organism.RLeg >= 1f || Organism.RLegDislocation )
				Organism.PainAdd += 20f;

			float dmg = (_kickCurbstomp ? 22f : 10f * (2f - _kickSpeedMul)) * (Organism.BerserkActive ? Organism.Berserk * 5f : 1f);
			var door = tr.GameObject?.GetComponentInParent<ZDoor>();
			if ( door.IsValid() )
			{
				door.Kick( this, dmg, dir );
				BroadcastKickSoundRpc( door.IsMetal ? 3 : 2, tr.HitPosition );
				return;
			}
			var other = tr.GameObject?.GetComponentInParent<ZPlayer>();
			var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
			var target = other ?? bridge?.OwnerPlayer;
			if ( target.IsValid() && target != this )
			{
				string hitBone = tr.Hitbox?.Bone?.Name ?? (_kickCurbstomp ? "ValveBiped.Bip01_Head1" : "ValveBiped.Bip01_Spine2");
				ZMath.BoneToHitGroupName( hitBone, out var hg );
				if ( target.Organism.IsValid() && target.Organism.BurnUntil > Time.Now )
					target.Organism.BurnUntil = 0f;
				target.Organism?.ApplyDamage( new ZDamageRequest
				{
					Amount = dmg,
					Type = ZDamageType.Club,
					Position = tr.HitPosition,
					Origin = traceStart,
					Direction = dir,
					Force = dir * dmg * 1000f,
					BoneName = hitBone,
					HitGroup = hg,
					Attacker = GameObject,
					WeaponId = "leg_kick",
					Penetration = 1f
				} );
				if ( !(target.Fake?.IsFaked ?? false) )
				{
					if ( target.Controller?.Body.IsValid() == true )
						target.Controller.Body.Velocity += dir * 150f;
					if ( Game.Random.Float() < 0.8f )
						target.Fake?.EnterFake( true, dir * MathF.Min( dmg * 1000f, 35000f ) );
				}
				BroadcastKickSoundRpc( 4, tr.HitPosition );
			}
			else
			{
				if ( tr.Body is not null )
					tr.Body.ApplyImpulseAt( tr.HitPosition, dir * MathF.Min( dmg * 200f, 9000f ) );
				BroadcastKickSoundRpc( 5, tr.HitPosition );
			}
		}
	}

	private static List<ZLootItem> BuildFakedLootList( ZPlayer target )
	{
		var list = new List<ZLootItem>();
		if ( !target.IsValid() ) return list;
		if ( target.Inventory.IsValid() )
		{
			var active = target.Inventory.ActiveItem;
			foreach ( var it in target.Inventory.Items )
			{
				// Exact sh_inventory.lua:76-79: hide faked player's currently held weapon from loot menu
				if ( it is null || it.WeaponId == "weapon_hands_sh" || it == active ) continue;
				list.Add( new ZLootItem
				{
					Kind = "weapon",
					Id = it.WeaponId,
					DisplayName = ZWeaponDatabase.Get( it.WeaponId )?.Name ?? it.WeaponId,
					Clip = it.Clip,
					Chambered = it.Chambered,
					MedPool = it.MedPool,
					BloodBagType = it.BloodBagType,
					Amount = Math.Max( 1, it.StackCount ),
					ItemJson = Json.Serialize( it )
				} );
			}
		}
		if ( target.Armor.IsValid() )
		{
			foreach ( var (slot, def, dur) in target.Armor.GetEquipped() )
			{
				if ( def is null || def.NoDrop || def.IsInbuilt ) continue;
				list.Add( new ZLootItem
				{
					Kind = "armor",
					Id = def.Id,
					DisplayName = def.Name,
					Amount = 1,
					Durability = dur,
					Vomited = slot == ZArmorSlot.Face && (target.Armor.FaceVomited || target.Organism?.MaskVomited == true)
				} );
			}
		}
		if ( target.Inventory.IsValid() )
		{
			foreach ( var kv in target.Inventory.Ammo )
			{
				if ( kv.Value <= 0 ) continue;
				list.Add( new ZLootItem
				{
					Kind = "ammo",
					Id = kv.Key,
					DisplayName = $"{kv.Key} x{kv.Value}",
					Amount = kv.Value
				} );
			}
		}
		return list;
	}

	private SceneTraceResult TraceLootTarget( Transform eye, float maxDist = 95f )
	{
		static bool IsLootable( GameObject go )
			=> go?.GetComponentInParent<ZLootProp>() is { IsBroken: false }
				|| go?.GetComponentInParent<ZCorpse>().IsValid() == true
				|| go?.GetComponentInParent<ZRagdollBridge>().IsValid() == true;

		var ray = IgnoreSelf( Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * maxDist ) )
			.WithoutTags( "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
		if ( ray.Hit && IsLootable( ray.GameObject ) )
			return ray;
		float maxSphereDist = ray.Hit ? MathF.Max( ray.Distance, 1f ) : maxDist;
		var sph = IgnoreSelf( Scene.Trace.Sphere( 5f, eye.Position, eye.Position + eye.Forward * maxSphereDist ) )
			.WithoutTags( "effect", "trigger", "pickup", "weapon", "localweapon" ).Run();
		if ( sph.Hit && IsLootable( sph.GameObject ) )
			return sph;
		return ray;
	}

	private bool HasLootLineOfSight( Vector3 eyePos, Vector3 targetPos, GameObject targetGo = null )
	{
		var aimPos = targetPos + Vector3.Up * 8f;
		var trace = IgnoreSelf( Scene.Trace.Ray( eyePos, aimPos ) )
			.WithoutTags( "player", "ragdoll", "corpse", "pickup", "weapon", "localweapon", "effect", "trigger" );
		if ( targetGo.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( targetGo );
		var tr = trace.Run();
		return !tr.Hit || tr.HitPosition.Distance( targetPos ) <= 28f;
	}

	public static void NotifyLootTargetClosed( Scene scene, Guid targetId )
	{
		if ( !scene.IsValid() || targetId == Guid.Empty ) return;
		var players = GetAllInScene( scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var p = players[i];
			if ( !p.IsValid() || p.IsBot || p._hostLootingTargetId != targetId ) continue;
			p._hostLootingTargetId = Guid.Empty;
			if ( p.IsLocalHuman )
			{
				if ( LootingTarget?.Id == targetId )
				{
					LootingTarget = null;
					LootingItems.Clear();
					LootingTitle = "";
					LootingIsBody = false;
					LootMenuOpen = false;
				}
			}
			else
			{
				p.CloseLootUiRpc( targetId );
			}
		}
	}

	private void PushLootUi( Guid targetId, string title, List<ZLootItem> items, bool openMenu, bool isBody )
	{
		if ( openMenu ) _hostLootingTargetId = targetId;
		if ( IsLocalHuman )
		{
			if ( !openMenu && (!LootingTarget.IsValid() || LootingTarget.Id != targetId || !LootMenuOpen) )
				return;
			LootingTarget = Scene.Directory.FindByGuid( targetId );
			LootingTitle = title;
			LootingIsBody = isBody;
			LootingItems = items.ToList();
			if ( openMenu )
			{
				InventoryMenuOpen = GameMenuOpen = BuyMenuOpen = RadialMenuOpen = false;
				LootMenuOpen = true;
			}
		}
		else
		{
			OpenLootUiRpc( targetId, title, Json.Serialize( items ), openMenu, isBody );
		}
	}

	private void RefreshOtherLooters( Guid targetId, string title, List<ZLootItem> items, bool isBody )
	{
		string cachedJson = null;
		var players = GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var other = players[i];
			if ( !other.IsValid() || other == this || other.IsBot || other._hostLootingTargetId != targetId ) continue;
			if ( other.IsLocalHuman )
			{
				if ( LootingTarget.IsValid() && LootingTarget.Id == targetId && LootMenuOpen )
				{
					LootingTitle = title;
					LootingIsBody = isBody;
					LootingItems = items.ToList();
				}
			}
			else
			{
				cachedJson ??= Json.Serialize( items );
				other.OpenLootUiRpc( targetId, title, cachedJson, openMenu: false, isBody: isBody );
			}
		}
	}

	private bool TryStripDuplicateFirearmAmmo( ZWeaponItem wi, ZWeaponDef def, out int added )
	{
		added = 0;
		if ( wi is null || def is null || !def.IsFirearm || !Inventory.IsValid() || string.IsNullOrEmpty( def.AmmoType ) )
			return false;
		int loaded = wi.Clip + (wi.Chambered ? 1 : 0);
		if ( loaded <= 0 ) return false;
		int before = Inventory.GetAmmo( def.AmmoType );
		Inventory.AddAmmo( def.AmmoType, loaded );
		added = Inventory.GetAmmo( def.AmmoType ) - before;
		if ( added <= 0 ) return false;

		int rem = added;
		if ( wi.Chambered && rem > 0 ) { wi.Chambered = false; rem--; }
		if ( rem > 0 && wi.Clip > 0 )
		{
			int takeClip = Math.Min( wi.Clip, rem );
			wi.Clip -= takeClip;
			if ( wi.Drum is not null )
			{
				int clear = takeClip;
				for ( int i = wi.Drum.Length - 1; i >= 0 && clear > 0; i-- )
				{
					if ( wi.Drum[i] == 1 ) { wi.Drum[i] = 0; clear--; }
				}
			}
		}
		return true;
	}

	private void Server_RequestLootOnly()
	{
		if ( !IsBot && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed ) return;
		var eye = GetEyeTransform();
		// Strict direct look trace ignoring floor pickups/weapons (sv_inventory.lua:498 eyeTrace, unified 95u hover range)
		var tr = TraceLootTarget( eye, 95f );
		if ( !tr.Hit ) return;
		var lootProp = tr.GameObject?.GetComponentInParent<ZLootProp>();
		if ( lootProp.IsValid() && !lootProp.IsBroken && HasLootLineOfSight( eye.Position, lootProp.GetCenter(), lootProp.GameObject ) )
		{
			lootProp.EnsureLootGenerated( this );
			BroadcastLootSoundRpc( true, lootProp.GetCenter() );
			PushLootUi( lootProp.GameObject.Id, "Container", lootProp.Loot, openMenu: true, isBody: false );
			return;
		}
		var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
		if ( corpse.IsValid() && HasLootLineOfSight( eye.Position, corpse.GetCenter() ) )
		{
			BroadcastLootSoundRpc( true, corpse.GetCenter() );
			string title = corpse.IdentityHidden ? "Unknown Corpse" : corpse.RpName;
			PushLootUi( corpse.GameObject.Id, title, corpse.Loot, openMenu: true, isBody: true );
			return;
		}
		if ( bridge.IsValid() && bridge.OwnerPlayer.IsValid() && bridge.OwnerPlayer != this
			&& bridge.OwnerPlayer.Organism is { Alive: true } && bridge.OwnerPlayer.Fake?.IsFaked == true )
		{
			var target = bridge.OwnerPlayer;
			var pelvis = target.Fake.GetPelvisPosition();
			if ( !HasLootLineOfSight( eye.Position, pelvis ) ) return;
			var list = BuildFakedLootList( target );
			BroadcastLootSoundRpc( true, pelvis );
			string title = (target.Armor?.HidesIdentity ?? false) ? "Unknown Body" : target.RpName;
			PushLootUi( target.GameObject.Id, title, list, openMenu: true, isBody: true );
		}
	}

	private void Server_RequestUseInteract( bool holdingRmb )
	{
		if ( !IsBot && Rpc.Caller != Network.Owner ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed ) return;
		var eye = GetEyeTransform();
		var tr = TraceInteract( eye, 95f );
		if ( !tr.Hit ) return;

		// VX poisoned prop check
		var propPoison = tr.GameObject?.GetComponentInParent<ZPoisonedProp>();
		if ( propPoison.IsValid() && propPoison.IsVxPoisoned )
		{
			propPoison.IsVxPoisoned = false;
			if ( Organism.Poison2Start <= 0f ) Organism.Poison2Start = Time.Now;
		}

		// Pickup
		var pickup = tr.GameObject?.GetComponentInParent<ZWorldPickup>();
		if ( pickup.IsValid() )
		{
			pickup.TryPickup( this );
			return;
		}

		// Recoverable tools / live ordnance / sensor mines
		var wedge = tr.GameObject?.GetComponentInParent<ZDoorWedge>();
		if ( wedge.IsValid() && wedge.TryPickup( this ) ) return;

		var throwable = tr.GameObject?.GetComponentInParent<ZThrowableWeapon>();
		if ( throwable.IsValid() && throwable.TryPickup( this ) ) return;

		var thrownMelee = tr.GameObject?.GetComponentInParent<ZThrownMeleeProp>();
		if ( thrownMelee.IsValid() && thrownMelee.TryPickup( this ) ) return;

		var dud = tr.GameObject?.GetComponentInParent<ZUnexplodedRocket>();
		if ( dud.IsValid() && dud.TryInteract( this ) ) return;

		var liveNade = tr.GameObject?.GetComponentInParent<ZThrownGrenade>();
		if ( liveNade.IsValid() && liveNade.TryPickupLive( this ) ) return;

		var placedExp = tr.GameObject?.GetComponentInParent<ZPlacedExplosive>();
		if ( placedExp.IsValid() && placedExp.WeaponId == "weapon_claymore" && !placedExp.MotionSensorEnabled && placedExp.ActivateSensor( this ) )
			return;

		// Door
		var door = tr.GameObject?.GetComponentInParent<ZDoor>();
		if ( door.IsValid() && !door.IsBroken )
		{
			door.Toggle( this );
			return;
		}

		// Bomb
		var bomb = tr.GameObject?.GetComponentInParent<ZBombEntity>();
		if ( bomb.IsValid() )
		{
			if ( bomb.HandleInteract( this ) ) return;
			if ( Fake?.IsFaked != true ) OpenBombKeypadRpc( bomb.GameObject.Id );
			return;
		}

		// While faked, plain E lifts head/looks around — never hijack mouse with loot UI (use E+Alt+Shift via RequestLootOnlyRpc)
		if ( Fake?.IsFaked == true ) return;

		// Lootable container prop (E or RMB+E)
		var lootProp = tr.GameObject?.GetComponentInParent<ZLootProp>();
		if ( lootProp.IsValid() && !lootProp.IsBroken && HasLootLineOfSight( eye.Position, lootProp.GetCenter(), lootProp.GameObject ) )
		{
			lootProp.EnsureLootGenerated( this );
			BroadcastLootSoundRpc( true, lootProp.GetCenter() );
			PushLootUi( lootProp.GameObject.Id, "Container", lootProp.Loot, openMenu: true, isBody: false );
			return;
		}

		// Corpse loot
		var corpse = tr.GameObject?.GetComponentInParent<ZCorpse>();
		if ( corpse.IsValid() && HasLootLineOfSight( eye.Position, corpse.GetCenter() ) )
		{
			BroadcastLootSoundRpc( true, corpse.GetCenter() );
			string title = corpse.IdentityHidden ? "Unknown Corpse" : corpse.RpName;
			PushLootUi( corpse.GameObject.Id, title, corpse.Loot, openMenu: true, isBody: true );
			return;
		}

		// Faked player loot (weapons, droppable armor, reserve ammo)
		var bridge = tr.GameObject?.GetComponentInParent<ZRagdollBridge>();
		if ( bridge.IsValid() && bridge.OwnerPlayer.IsValid() && bridge.OwnerPlayer != this
			&& bridge.OwnerPlayer.Organism is { Alive: true } && bridge.OwnerPlayer.Fake?.IsFaked == true )
		{
			var target = bridge.OwnerPlayer;
			var pelvis = target.Fake.GetPelvisPosition();
			if ( !HasLootLineOfSight( eye.Position, pelvis ) ) return;
			var list = BuildFakedLootList( target );
			BroadcastLootSoundRpc( true, pelvis );
			string title = (target.Armor?.HidesIdentity ?? false) ? "Unknown Body" : target.RpName;
			PushLootUi( target.GameObject.Id, title, list, openMenu: true, isBody: true );
			return;
		}
	}

	private void Server_RequestTakeLootItem( Guid targetId, int index )
	{
		if ( !IsBot && Rpc.Caller != Network.Owner ) return;
		if ( Time.Now < _nextTakeLootTime ) return;
		if ( !Organism.IsValid() || !Organism.Alive || Organism.Otrub || Organism.Handcuffed ) return;
		var go = Scene.Directory.FindByGuid( targetId );
		if ( !go.IsValid() ) return;
		var eyePos = GetEyeTransform().Position;

		var lootProp = go.GetComponent<ZLootProp>();
		if ( lootProp.IsValid() && !lootProp.IsBroken )
		{
			var lpPos = lootProp.GetCenter();
			if ( lpPos.Distance( eyePos ) > 145f || !HasLootLineOfSight( eyePos, lpPos, lootProp.GameObject ) ) return;
			if ( index < 0 || index >= lootProp.Loot.Count )
			{
				PushLootUi( targetId, "Container", lootProp.Loot, openMenu: false, isBody: false );
				return;
			}
			_nextTakeLootTime = Time.Now + 0.35f;
			var lpItem = lootProp.Loot[index];
			bool lpRemove = true;
			bool lpOk = false;

			if ( lpItem.Kind == "ammo" && Inventory.IsValid() && lpItem.Amount > 0 )
			{
				int before = Inventory.GetAmmo( lpItem.Id );
				Inventory.AddAmmo( lpItem.Id, lpItem.Amount );
				int added = Inventory.GetAmmo( lpItem.Id ) - before;
				if ( added <= 0 )
				{
					ChatNotice( "Ammo is full.", ZNotifyTone.Warn );
					return;
				}
				if ( added < lpItem.Amount )
				{
					lpItem.Amount -= added;
					lpItem.DisplayName = $"{lpItem.Id} x{lpItem.Amount}";
					lpRemove = false;
				}
				ChatNotice( $"Took {lpItem.Id} x{added}.", ZNotifyTone.Neutral );
				lpOk = true;
			}
			else if ( lpItem.Kind == "weapon" && Inventory.IsValid() && Inventory.HasWeapon( lpItem.Id )
				&& ZWeaponDatabase.Get( lpItem.Id ) is { IsFirearm: true } lpDupDef )
			{
				ZWeaponItem wi = null;
				if ( !string.IsNullOrEmpty( lpItem.ItemJson ) )
				{
					try { wi = Json.Deserialize<ZWeaponItem>( lpItem.ItemJson ); } catch { }
				}
				wi ??= ZWeaponItem.Create( lpItem.Id, false );
				if ( wi is not null )
				{
					if ( string.IsNullOrEmpty( lpItem.ItemJson ) )
					{
						wi.Clip = lpItem.Clip;
						wi.Chambered = lpItem.Chambered;
					}
					if ( TryStripDuplicateFirearmAmmo( wi, lpDupDef, out int added ) )
					{
						lpItem.Clip = wi.Clip;
						lpItem.Chambered = wi.Chambered;
						lpItem.ItemJson = Json.Serialize( wi );
						lpRemove = false;
						lpOk = true;
						ChatNotice( $"Stripped {added} {lpDupDef.AmmoType} rounds from {lpDupDef.Name}.", ZNotifyTone.Neutral );
					}
					else
					{
						ChatNotice( (wi.Clip + (wi.Chambered ? 1 : 0)) <= 0 ? "Already carrying this weapon (empty)." : "Already carrying this weapon and ammo is full.", ZNotifyTone.Warn );
						return;
					}
				}
			}
			else if ( TryGrantLootItem( lpItem ) )
			{
				lpOk = true;
			}
			else
			{
				ChatNotice( "Cannot equip or carry that item.", ZNotifyTone.Warn );
				return;
			}

			if ( !lpOk ) return;
			if ( lpRemove ) lootProp.Loot.RemoveAt( index );
			BroadcastLootSoundRpc( false, eyePos );
			PushLootUi( targetId, "Container", lootProp.Loot, openMenu: false, isBody: false );
			RefreshOtherLooters( targetId, "Container", lootProp.Loot, isBody: false );
			return;
		}

		var corpse = go.GetComponent<ZCorpse>();
		if ( corpse.IsValid() )
		{
			var cPos = corpse.GetCenter();
			if ( cPos.Distance( eyePos ) > 145f || !HasLootLineOfSight( eyePos, cPos ) ) return;
			string title = corpse.IdentityHidden ? "Unknown Corpse" : corpse.RpName;
			if ( index < 0 || index >= corpse.Loot.Count )
			{
				PushLootUi( targetId, title, corpse.Loot, openMenu: false, isBody: true );
				return;
			}
			_nextTakeLootTime = Time.Now + 0.35f;
			var item = corpse.Loot[index];
			bool removeItem = true;
			bool succeeded = false;

			if ( item.Kind == "ammo" && Inventory.IsValid() && item.Amount > 0 )
			{
				int before = Inventory.GetAmmo( item.Id );
				Inventory.AddAmmo( item.Id, item.Amount );
				int added = Inventory.GetAmmo( item.Id ) - before;
				if ( added <= 0 )
				{
					ChatNotice( "Ammo is full.", ZNotifyTone.Warn );
					return;
				}
				if ( added < item.Amount )
				{
					item.Amount -= added;
					item.DisplayName = $"{item.Id} x{item.Amount}";
					removeItem = false;
				}
				ChatNotice( $"Took {item.Id} x{added}.", ZNotifyTone.Neutral );
				succeeded = true;
			}
			else if ( item.Kind == "weapon" && Inventory.IsValid() && Inventory.HasWeapon( item.Id )
				&& ZWeaponDatabase.Get( item.Id ) is { IsFirearm: true } dupDef )
			{
				ZWeaponItem wi = null;
				if ( !string.IsNullOrEmpty( item.ItemJson ) )
				{
					try { wi = Json.Deserialize<ZWeaponItem>( item.ItemJson ); } catch { }
				}
				wi ??= ZWeaponItem.Create( item.Id, false );
				if ( wi is not null )
				{
					if ( string.IsNullOrEmpty( item.ItemJson ) )
					{
						wi.Clip = item.Clip;
						wi.Chambered = item.Chambered;
					}
					if ( TryStripDuplicateFirearmAmmo( wi, dupDef, out int added ) )
					{
						item.Clip = wi.Clip;
						item.Chambered = wi.Chambered;
						item.ItemJson = Json.Serialize( wi );
						removeItem = false;
						succeeded = true;
						ChatNotice( $"Stripped {added} {dupDef.AmmoType} rounds from {dupDef.Name}.", ZNotifyTone.Neutral );
					}
					else
					{
						ChatNotice( (wi.Clip + (wi.Chambered ? 1 : 0)) <= 0 ? "Already carrying this weapon (empty)." : "Already carrying this weapon and ammo is full.", ZNotifyTone.Warn );
						return;
					}
				}
			}
			else if ( TryGrantLootItem( item ) )
			{
				succeeded = true;
			}
			else
			{
				ChatNotice( "Cannot equip or carry that item.", ZNotifyTone.Warn );
				return;
			}

			if ( !succeeded ) return;
			if ( removeItem )
			{
				corpse.Loot.RemoveAt( index );
				if ( item.Kind == "armor" )
					corpse.RemoveWornArmorVisual( item.Id );
			}
			corpse.HasLoot = corpse.Loot.Count > 0;
			BroadcastLootSoundRpc( false, eyePos );
			title = corpse.IdentityHidden ? "Unknown Corpse" : corpse.RpName;
			PushLootUi( targetId, title, corpse.Loot, openMenu: false, isBody: true );
			RefreshOtherLooters( targetId, title, corpse.Loot, isBody: true );
			return;
		}

		var targetPly = go.GetComponent<ZPlayer>();
		if ( targetPly.IsValid() && targetPly != this && targetPly.Organism is { Alive: true } && targetPly.Fake?.IsFaked == true )
		{
			var pelvis = targetPly.Fake.GetPelvisPosition();
			if ( pelvis.Distance( eyePos ) > 145f || !HasLootLineOfSight( eyePos, pelvis ) ) return;

			var activeItem = targetPly.Inventory?.ActiveItem;
			var nonHands = targetPly.Inventory.IsValid()
				? targetPly.Inventory.Items.Where( x => x is not null && x.WeaponId != "weapon_hands_sh" && x != activeItem ).ToList()
				: new List<ZWeaponItem>();
			var armors = targetPly.Armor.IsValid()
				? targetPly.Armor.GetEquipped().Where( x => x.Def is not null && !x.Def.NoDrop && !x.Def.IsInbuilt ).ToList()
				: new List<(ZArmorSlot Slot, ZArmorDef Def, float Dur)>();
			var ammos = targetPly.Inventory.IsValid()
				? targetPly.Inventory.Ammo.Where( kv => kv.Value > 0 ).ToList()
				: new List<KeyValuePair<string, int>>();

			int totalCount = nonHands.Count + armors.Count + ammos.Count;
			if ( index < 0 || index >= totalCount )
			{
				var staleRefresh = BuildFakedLootList( targetPly );
				string staleTitle = (targetPly.Armor?.HidesIdentity ?? false) ? "Unknown Body" : targetPly.RpName;
				PushLootUi( targetId, staleTitle, staleRefresh, openMenu: false, isBody: true );
				return;
			}

			_nextTakeLootTime = Time.Now + 0.35f;
			bool took = false;
			if ( index < nonHands.Count )
			{
				var steal = nonHands[index];
				var def = ZWeaponDatabase.Get( steal.WeaponId );
				if ( Inventory.IsValid() && def is { IsFirearm: true } && Inventory.HasWeapon( steal.WeaponId ) )
				{
					if ( TryStripDuplicateFirearmAmmo( steal, def, out int added ) )
					{
						targetPly.Inventory.PushSync();
						ChatNotice( $"Stripped {added} {def.AmmoType} rounds from {def.Name}.", ZNotifyTone.Neutral );
						took = true;
					}
					else
					{
						ChatNotice( (steal.Clip + (steal.Chambered ? 1 : 0)) <= 0 ? "Already carrying this weapon (empty)." : "Already carrying this weapon and ammo is full.", ZNotifyTone.Warn );
					}
				}
				else
				{
					ZWeaponItem cloned = null;
					try { cloned = Json.Deserialize<ZWeaponItem>( Json.Serialize( steal ) ); } catch { }
					cloned ??= steal;
					if ( Inventory?.Give( steal.WeaponId, 0, false, cloned ) is not null )
					{
						targetPly.Inventory.RemoveItem( steal );
						ChatNotice( $"Took {def?.Name ?? steal.WeaponId}.", ZNotifyTone.Neutral );
						took = true;
					}
					else
					{
						ChatNotice( "Cannot carry that item.", ZNotifyTone.Warn );
					}
				}
			}
			else if ( index < nonHands.Count + armors.Count )
			{
				var (slot, def, dur) = armors[index - nonHands.Count];
				bool srcVomited = slot == ZArmorSlot.Face && (targetPly.Armor.FaceVomited || targetPly.Organism?.MaskVomited == true);
				if ( CanLootArmor( def ) && Armor.Equip( def.Id, dur, dropExisting: true, vomited: srcVomited ) )
				{
					targetPly.Armor.DropSlot( slot, spawnPickup: false );
					ChatNotice( $"Took {def.Name}.", ZNotifyTone.Neutral );
					took = true;
				}
				else
				{
					ChatNotice( "Cannot equip that armor.", ZNotifyTone.Warn );
				}
			}
			else if ( index < totalCount && Inventory.IsValid() )
			{
				var kv = ammos[index - nonHands.Count - armors.Count];
				int before = Inventory.GetAmmo( kv.Key );
				Inventory.AddAmmo( kv.Key, kv.Value );
				int added = Inventory.GetAmmo( kv.Key ) - before;
				if ( added > 0 )
				{
					targetPly.Inventory.TakeAmmo( kv.Key, added );
					ChatNotice( $"Took {kv.Key} x{added}.", ZNotifyTone.Neutral );
					took = true;
				}
				else
				{
					ChatNotice( "Ammo is full.", ZNotifyTone.Warn );
				}
			}

			if ( took )
			{
				BroadcastLootSoundRpc( false, eyePos );
				var refreshed = BuildFakedLootList( targetPly );
				string title = (targetPly.Armor?.HidesIdentity ?? false) ? "Unknown Body" : targetPly.RpName;
				PushLootUi( targetId, title, refreshed, openMenu: false, isBody: true );
				RefreshOtherLooters( targetId, title, refreshed, isBody: true );
			}
		}
	}

	private bool CanLootArmor( ZArmorDef def )
		=> def is { NoDrop: false, IsInbuilt: false } && Armor.IsValid() && string.IsNullOrEmpty( Armor.GetSlotId( def.Slot ) );

	private bool TryGrantLootItem( ZLootItem item )
	{
		if ( item is null ) return false;
		if ( item.Kind == "weapon" )
		{
			ZWeaponItem wi = null;
			if ( !string.IsNullOrEmpty( item.ItemJson ) )
			{
				try { wi = Json.Deserialize<ZWeaponItem>( item.ItemJson ); } catch { }
			}
			if ( wi is null )
			{
				wi = ZWeaponItem.Create( item.Id, false );
				if ( wi is not null )
				{
					wi.Clip = item.Clip; wi.Chambered = item.Chambered;
					if ( item.MedPool > 0f ) wi.MedPool = item.MedPool;
					wi.BloodBagType = item.BloodBagType;
					wi.StackCount = Math.Max( 1, item.Amount );
				}
			}
			return wi is not null && Inventory.IsValid() && Inventory.Give( item.Id, 0, false, wi ) is not null;
		}
		if ( item.Kind == "armor" && Armor.IsValid() )
			return CanLootArmor( ZArmorDatabase.Get( item.Id ) ) && Armor.Equip( item.Id, item.Durability, dropExisting: true, vomited: item.Vomited );
		if ( item.Kind == "ammo" && Inventory.IsValid() && item.Amount > 0 )
		{
			Inventory.AddAmmo( item.Id, item.Amount );
			return true;
		}
		return false;
	}
}
