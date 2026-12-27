namespace ZCity;

public sealed partial class ZCorpse
{
	public static ZCorpse SpawnFromPlayer( ZPlayer player, string deathCause, bool explodeHead, Vector3? killForce = null )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return null;

		bool faked = player.Fake.IsValid() && player.Fake.IsFaked;
		bool headGone = explodeHead || (player.Organism?.HeadAmputated ?? false);
		var go = new GameObject( true, $"Corpse_{player.RpName}" );
		go.Tags.Add( "ragdoll" );
		go.Tags.Add( "corpse" );
		go.Tags.Add( "ragdoll_pass" );
		if ( faked && player.Fake.RagdollObject.IsValid() )
		{
			go.WorldTransform = player.Fake.RagdollObject.WorldTransform.WithScale( 1f );
		}
		else
		{
			float spawnYaw = player.Retarget.IsValid() ? player.Retarget.GoalFeetYaw : player.SyncedEyeAngles.yaw;
			var spawnPos = faked ? player.Fake.GetPelvisPosition() : player.WorldPosition;
			go.WorldTransform = new Transform(
				ZFakeRagdoll.IsFinite( spawnPos ) ? spawnPos : Vector3.Zero,
				Rotation.FromYaw( float.IsFinite( spawnYaw ) ? spawnYaw : 0f ) );
		}

		var srcRenderer = (faked && player.Fake.RagdollRenderer.IsValid())
			? player.Fake.RagdollRenderer
			: (player.HasGModBody && player.GModBodyRenderer.IsValid() ? player.GModBodyRenderer : player.BodyRenderer);
		bool isValve = faked ? player.Fake.IsValveRagdoll : player.HasGModBody;

		var smr = go.AddComponent<SkinnedModelRenderer>();
		smr.Model = (srcRenderer.IsValid() && srcRenderer.Model is not null) ? srcRenderer.Model : Model.Load( ZModels.Human );
		smr.UseAnimGraph = false;
		smr.CreateBoneObjects = true;
		smr.RenderType = ModelRenderer.ShadowRenderType.On;

		if ( srcRenderer.IsValid() )
		{
			ZPlayer.CopyAppearanceOverrides( srcRenderer, smr );
			foreach ( var child in srcRenderer.GameObject.Children )
			{
				if ( !child.IsValid() || !child.Enabled || !child.Tags.Has( "clothing" ) ) continue;
				// Avoid duplicating armor/accessory/bandage/teamband bonemerge children that ZCorpse rebuilds authoritatively from synced state
				if ( child.Name.StartsWith( "ArmorBM_", StringComparison.Ordinal )
					|| child.Name.StartsWith( "AccBM_", StringComparison.Ordinal )
					|| child.Name == "BandageOverlay"
					|| child.Name == "TeamBandOverlay" ) continue;
				var cSrc = child.GetComponent<SkinnedModelRenderer>();
				if ( !cSrc.IsValid() || cSrc.Model is null ) continue;
				var cGo = new GameObject( true, child.Name ) { Parent = go };
				cGo.Tags.Add( "clothing" );
				var cSmr = cGo.AddComponent<SkinnedModelRenderer>();
				cSmr.Model = cSrc.Model;
				cSmr.UseAnimGraph = false;
				cSmr.BoneMergeTarget = smr;
				cSmr.MaterialGroup = cSrc.MaterialGroup;
				cSmr.RenderType = ModelRenderer.ShadowRenderType.On;
				ZPlayer.CopyAppearanceOverrides( cSrc, cSmr );
			}
		}

		var mp = go.AddComponent<ModelPhysics>();
		mp.Model = smr.Model;
		mp.Renderer = smr;
		// Capture exact live FakeRagdoll physics bodies BEFORE clearing any 1P head/TPIK visual overrides on srcRenderer
		var initVel = ZFakeRagdoll.ClampLen( player.GetVelocity(), 1800f );
		Vector3 headVel = initVel;
		Dictionary<int, (Vector3 Pos, Rotation Rot, Vector3 Vel, Vector3 AngVel)> fakeBones = null;
		if ( faked && player.Fake.RagdollPhysics.IsValid() )
		{
			var fHead = player.Fake.GetBonePhysicsBody( "head" );
			if ( fHead is not null && ZFakeRagdoll.IsFinite( fHead.Velocity ) ) headVel = fHead.Velocity;
			fakeBones = new Dictionary<int, (Vector3, Rotation, Vector3, Vector3)>();
			foreach ( var fp in player.Fake.RagdollPhysics.Bodies )
			{
				var fpb = fp.Component.IsValid() ? fp.Component.PhysicsBody : null;
				if ( fpb is null ) continue;
				fakeBones[fp.Bone] = (fpb.Position, fpb.Rotation, fpb.Velocity, fpb.AngularVelocity);
			}
			// Clear 1P head-shrink / visual TPIK SetBoneOverrides on the dying FakeRagdoll before CopyBonesFrom
			// (HandleDeath destroys FakeRagdoll immediately after SpawnFromPlayer).
			if ( player.Fake.RagdollRenderer.IsValid() )
				player.Fake.RagdollRenderer.SceneModel?.ClearBoneOverrides();
		}
		// NEVER pass copyVelocities: true — CopyBonesFrom on a SetBoneOverride/SmoothUnfake renderer injects
		// corrupted finite-difference linear & angular velocities that detonate Rubikon ragdoll joints!
		if ( srcRenderer.IsValid() ) mp.CopyBonesFrom( srcRenderer, false );
		if ( isValve )
		{
			ZValveBipedRetarget.ApplyValveIdealMasses( mp );
			// Exact sv_tier_0.lua:199 fallback: bones not listed in IdealMassPlayer default to 4 kg
			foreach ( var part in mp.Bodies )
			{
				if ( part.Component.IsValid() && part.Component.MassOverride <= 0.001f )
					part.Component.MassOverride = 4f;
			}
		}

		// Sanitize ALL created bone objects (including non-physics bones) back to unit scale so 1P shrunk Head1 never leaks
		ZFakeRagdoll.SanitizeRagdollBoneObjects( smr );
		// Inherit exact velocity (per-bone from FakeRagdoll or standing velocity), zero bogus AngularVelocity,
		// prevent 1P Head1-in-Spine4 overlap, & enforce DragDisabler damping (0.2)
		ZFakeRagdoll.InitializeRagdollBodies( mp, smr, go, initVel, fakeBones, isValve, overrideHeadRot: null );

		var corpse = go.AddComponent<ZCorpse>();
		corpse.Physics = mp;
		corpse.Renderer = smr;
		corpse.IsValveModel = isValve;
		corpse.IsFemale = player.IsFemaleModel;
		corpse.RpName = headGone ? "Beheaded body" : player.RpName;
		corpse.DeathCause = deathCause;
		corpse.DeathTime = Time.Now;
		corpse.HeadExploded = headGone;
		corpse.HasInbuiltIdentityMask = player.Armor.IsValid() && player.Armor.GetEquipped().Any( x => x.Def is { IsInbuilt: true, HidesIdentity: true } );
		corpse.IdentityHidden = headGone || (player.Armor?.HidesIdentity ?? false);
		corpse.OutfitId = player.OutfitId;
		corpse.CitizenModelKey = player.CitizenModelKey;
		corpse.JacketKey = player.JacketKey;
		corpse.PantsKey = player.PantsKey;
		corpse.BootsKey = player.BootsKey;
		corpse.FacemapIndex = player.FacemapIndex;
		corpse.GloveIndex = player.GloveIndex;
		corpse.HatAccessory = player.HatAccessory;
		corpse.FaceAccessory = player.FaceAccessory;
		corpse.BodyAccessory = player.BodyAccessory;
		corpse.PlayerColor = player.PlayerData.IsValid() ? player.PlayerData.PlayerColor : new Color( 0.72f, 0.12f, 0.12f );
		corpse.PlayerClass = player.PlayerClass;
		corpse.SlugcatVariant = player.SlugcatVariant;
		corpse.Disguised = player.DisguisedAsTraitor;
		corpse.TourniquetMask = player.TourniquetMask;
		corpse.BandagedMask = player.BandagedMask;
		corpse.Team = player.Team;
		corpse.HasTeamBand = ZGameManager.Current?.ModeId is ZGameModeId.TDM or ZGameModeId.CStrike or ZGameModeId.GangWars or ZGameModeId.Riot or ZGameModeId.CrisisResponse or ZGameModeId.HL2DM;
		corpse.Handcuffed = player.Organism?.Handcuffed == true;
		corpse.SkinSeed = Math.Abs( player.GameObject.Id.GetHashCode() );
		corpse.AttachImpactRelays();

		bool neckBroken = (faked && player.Fake.IsNeckBroken) || (player.Organism?.NeckBroken ?? false);
		if ( player.Organism.IsValid() )
		{
			var o = player.Organism;
			corpse.BulletWounds = o.BulletWounds;
			corpse.StabWounds = o.StabWounds;
			corpse.SlashWounds = o.SlashWounds;
			corpse.Bruises = o.Bruises;
			corpse.Burns = o.Burns;
			corpse.ExplosionWounds = o.ExplosionWounds;
			corpse.Blood = o.Blood;
			corpse.Bleed = o.BleedRate;
			corpse.CantCheckPulse = o.CantCheckPulse;
			corpse.AmpLArm = o.LArmAmputated;
			corpse.AmpRArm = o.RArmAmputated;
			corpse.AmpLLeg = o.LLegAmputated;
			corpse.AmpRLeg = o.RLegAmputated;
			bool hasFountain = headGone || o.LArmAmputated || o.RArmAmputated || o.LLegAmputated || o.RLegAmputated;
			corpse.FountainPulse = hasFountain ? Math.Clamp( o.Pulse, 20f, 70f ) : 0f;
			// Rigor mortis headshot tremor (4..7s window so corpses settle cleanly for physics sleep)
			if ( (o.Brain > 0f || o.Skull > 0f) && !headGone && Game.Random.Float() < 0.95f )
				corpse._spasmUntil = Time.Now + Game.Random.Float( 4f, 7f );
		}

		// Disable physics collisions & mass on exploded head / amputated limbs (exact headgib/init_sv.lua:12-15)
		corpse.ApplyDisabledLimbPhysics();
		if ( neckBroken && !headGone )
			corpse.ApplyBrokenNeckJoint();

		// Drop active drawn weapon at right hand before exporting remaining inventory to loot
		if ( player.Inventory.IsValid() && player.Inventory.ActiveItem is { } activeItem
			&& !string.Equals( activeItem.WeaponId, "weapon_hands_sh", StringComparison.OrdinalIgnoreCase )
			&& !string.Equals( activeItem.WeaponId, "weapon_hg_coolhands", StringComparison.OrdinalIgnoreCase )
			&& !string.Equals( activeItem.WeaponId, "weapon_zombclaws", StringComparison.OrdinalIgnoreCase )
			&& ZWeaponDatabase.Get( activeItem.WeaponId )?.Category != ZWeaponCategory.Hands )
		{
			Vector3 safeOrigin = corpse.GetCenter() + Vector3.Up * 8f;
			Vector3 handPos = corpse.TryGetLiveBoneWorld( "ValveBiped.Bip01_R_Hand", out var rhTx )
				? rhTx.Position
				: safeOrigin + Vector3.Up * 4f;
			if ( !ZFakeRagdoll.IsFinite( handPos ) ) handPos = safeOrigin;
			if ( corpse.Scene.IsValid() && ZFakeRagdoll.IsFinite( safeOrigin ) && safeOrigin.DistanceSquared( handPos ) > 1f )
			{
				var dropTr = corpse.Scene.Trace.Ray( safeOrigin, handPos )
					.IgnoreGameObjectHierarchy( go )
					.WithoutTags( "player", "ragdoll", "corpse", "pickup", "effect", "trigger", "weapon", "localweapon" ).Run();
				if ( dropTr.Hit && ZFakeRagdoll.IsFinite( dropTr.HitPosition ) )
					handPos = dropTr.HitPosition + dropTr.Normal * 4f;
			}
			player.Inventory.RemoveItem( activeItem );
			ZWorldPickup.SpawnWeapon( corpse.Scene, activeItem, handPos, initVel * 0.4f );
		}

		// Capture worn armor visuals BEFORE ExportToLoot clears player.Armor
		if ( player.Armor.IsValid() )
		{
			var wornIds = new List<string>();
			foreach ( var (_, adef, _) in player.Armor.GetEquipped() )
			{
				if ( adef is null || adef.IsInbuilt ) continue;
				if ( headGone && adef.Slot is ZArmorSlot.Head or ZArmorSlot.Face or ZArmorSlot.Eyes or ZArmorSlot.Ears ) continue;
				wornIds.Add( adef.Id );
			}
			corpse.WornArmorCsv = string.Join( ",", wornIds );
		}

		player.Inventory?.ExportToLoot( corpse.Loot );
		player.Armor?.ExportToLoot( corpse.Loot );

		// On head explosion, pop non-NoDrop head/face armor into physical pickups (headgib/init_sv.lua:174-182)
		var headWorldPos = corpse.TryGetLiveBoneWorld( isValve ? "ValveBiped.Bip01_Head1" : "head", out var hTx )
			? hTx.Position
			: corpse.GetNeckTransform().Position;
		if ( headGone )
			corpse.PopHeadAndFaceArmorOnHeadGib( headWorldPos );

		corpse.HasLoot = corpse.Loot.Count > 0;
		corpse.ForensicReport = corpse.GetForensicText();

		go.NetworkSpawn( true, null );
		ZFakeRagdoll.GuardCrazyPhysics( mp );
		ZThrowableWeapon.TransferLodgedToCorpse( player.GameObject.Id, go.Id );
		ZThrownMeleeProp.TransferLodgedToCorpse( player.GameObject.Id, go.Id );

		if ( explodeHead )
		{
			Vector3 orgForce = player.Organism.IsValid() ? player.Organism.LastHitForce : Vector3.Zero;
			Vector3 shotForce = killForce.HasValue && ZFakeRagdoll.IsFinite( killForce.Value ) && killForce.Value.LengthSquared > 1f
				? killForce.Value
				: (ZFakeRagdoll.IsFinite( orgForce ) && orgForce.LengthSquared > 1f
					? orgForce
					: (headVel.LengthSquared > 100f
						? headVel.Normal * Math.Clamp( headVel.Length * 3f, 450f, 1400f ) + Vector3.Up * 250f
						: Vector3.Up * 800f));
			corpse.TriggerHeadExplosionFxRpc( corpse.GetNeckTransform().Position, ZFakeRagdoll.ClampLen( shotForce, 2500f ), false );
		}

		RegisterCorpse( corpse );
		return corpse;
	}

	private void AttachImpactRelays()
	{
		if ( !Networking.IsHost || !Physics.IsValid() ) return;
		foreach ( var part in Physics.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			var relay = part.Component.GameObject.GetComponent<ZCorpseImpactRelay>()
				?? part.Component.GameObject.AddComponent<ZCorpseImpactRelay>();
			relay.OwnerCorpse = this;
		}
	}

	internal void HandleBodyCollision( Collision collision )
	{
		if ( !Networking.IsHost || !IsValid ) return;
		float normalSpd = MathF.Abs( collision.Contact.NormalSpeed );
		float contactSpd = collision.Contact.Speed.Length;
		float spd = MathF.Max( normalSpd, contactSpd );
		if ( !float.IsFinite( spd ) || spd < 120f ) return;

		var hitPos = ZFakeRagdoll.IsFinite( collision.Contact.Point ) ? collision.Contact.Point : GetCenter();
		bool isWorld = collision.Other.Body is null || collision.Other.Body.BodyType == PhysicsBodyType.Static;
		float now = Time.Now;

		if ( isWorld && (normalSpd >= 406f || spd * spd >= 165000f) && now >= _nextFallFoley )
		{
			_nextFallFoley = now + 1.0f;
			_nextBodyThud = now + 0.35f;
			PlayImpactAudioRpc( hitPos, isHeavyWorld: true, spd );
		}
		else if ( spd >= 120f && now >= _nextBodyThud )
		{
			_nextBodyThud = now + 0.25f;
			PlayImpactAudioRpc( hitPos, isHeavyWorld: false, spd );
		}
	}

	private void PopHeadAndFaceArmorOnHeadGib( Vector3 headPos )
	{
		if ( !Networking.IsHost || !Scene.IsValid() ) return;
		if ( !ZFakeRagdoll.IsFinite( headPos ) ) headPos = GetCenter() + Vector3.Up * 10f;
		bool changed = false;
		for ( int i = Loot.Count - 1; i >= 0; i-- )
		{
			var item = Loot[i];
			if ( item is null || !string.Equals( item.Kind, "armor", StringComparison.OrdinalIgnoreCase ) ) continue;
			var adef = ZArmorDatabase.Get( item.Id );
			if ( adef is null || adef.NoDrop || adef.Slot is not (ZArmorSlot.Head or ZArmorSlot.Face or ZArmorSlot.Eyes or ZArmorSlot.Ears) ) continue;
			Loot.RemoveAt( i );
			RemoveWornArmorVisual( item.Id );
			float dropDur = item.Durability > 0f ? item.Durability : 0.01f;
			ZWorldPickup.SpawnArmor( Scene, item.Id, dropDur, headPos + Vector3.Up * 4f, Vector3.Up * 110f + Vector3.Random * 70f, item.Vomited );
			changed = true;
		}
		if ( changed ) HasLoot = Loot.Count > 0;
	}


	public static ZCorpse SpawnDecoyCorpse( Scene scene, Vector3 pos, bool wildWest )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var go = new GameObject( true, "Corpse_Victim" );
		go.Tags.Add( "ragdoll" );
		go.Tags.Add( "corpse" );
		go.Tags.Add( "ragdoll_pass" );
		go.WorldPosition = (ZFakeRagdoll.IsFinite( pos ) ? pos : Vector3.Zero) + Vector3.Up * 8f;

		var smr = go.AddComponent<SkinnedModelRenderer>();
		smr.UseAnimGraph = false;
		smr.CreateBoneObjects = true;
		var cit = Game.Random.FromArray( ZGModCatalog.CitizenModels );
		string resolved = ZGModContent.ResolvePath( cit.Model );
		bool isValve = false;
		Color[] decoyPalette =
		[
			new( 0.72f, 0.16f, 0.16f ), new( 0.24f, 0.36f, 0.56f ), new( 0.30f, 0.42f, 0.24f ),
			new( 0.26f, 0.27f, 0.30f ), new( 0.68f, 0.58f, 0.42f ), new( 0.84f, 0.84f, 0.82f ),
			new( 0.18f, 0.44f, 0.32f ), new( 0.54f, 0.28f, 0.62f )
		];
		Color decoyCol = Game.Random.FromArray( decoyPalette );
		string jk = "normal", pk = "casual";
		var preset = wildWest ? ZAppearanceDatabase.GetPreset( "cls_cowboy" ) : ZAppearanceDatabase.RandomCivilian();

		if ( !string.IsNullOrEmpty( resolved ) )
		{
			var mdl = ZGModContent.GetModelOrFallback( resolved, ZModels.Human, l =>
			{
				if ( smr.IsValid() )
				{
					smr.Model = l;
					ZPlayer.ApplyCitizenMaterials( smr, cit.Key, jk, pk, "normal", 0, 0, false, ZPlayerClassId.Default, 0, decoyCol );
				}
			}, out bool ok );
			smr.Model = mdl;
			if ( ok )
			{
				isValve = true;
				var pool = cit.IsFemale ? ZGModCatalog.ClothesKeysFemale : ZGModCatalog.ClothesKeysMale;
				jk = Game.Random.FromArray( pool );
				pk = Game.Random.FromArray( pool );
				ZPlayer.ApplyCitizenMaterials( smr, cit.Key, jk, pk, "normal", 0, 0, false, ZPlayerClassId.Default, 0, decoyCol );
			}
		}
		if ( !isValve )
		{
			smr.Model = Model.Load( ZModels.Human );
			var cc = new ClothingContainer();
			foreach ( var p in preset.ClothingPaths )
			{
				var c = ZAppearanceDatabase.LoadClothing( p );
				if ( c is not null ) cc.Add( c );
			}
			var dresser = Dresser.GetOrCreate( smr );
			dresser.UpdateAppearance( cc );
			dresser.Apply( cc );
		}

		var mp = go.AddComponent<ModelPhysics>();
		mp.Model = smr.Model;
		mp.Renderer = smr;
		if ( isValve )
		{
			ZValveBipedRetarget.ApplyValveIdealMasses( mp );
			foreach ( var part in mp.Bodies )
			{
				if ( part.Component.IsValid() && part.Component.MassOverride <= 0.001f )
					part.Component.MassOverride = 4f;
			}
		}
		foreach ( var part in mp.Bodies )
		{
			if ( !part.Component.IsValid() ) continue;
			part.Component.Tags.Add( "ragdoll" );
			part.Component.Tags.Add( "ragdoll_pass" );
			if ( part.Component.PhysicsBody is { } pb )
			{
				foreach ( var col in part.Component.GameObject.GetComponents<Collider>() )
					if ( col.IsValid() ) col.Friction = ZFakeRagdoll.RagdollColliderFriction;
				foreach ( var sh in pb.Shapes )
					if ( sh is not null ) sh.Friction = ZFakeRagdoll.RagdollColliderFriction;
				pb.LinearDamping = 0.35f;
				pb.AngularDamping = 0.45f;
			}
		}

		var corpse = go.AddComponent<ZCorpse>();
		corpse.Physics = mp;
		corpse.Renderer = smr;
		corpse.IsValveModel = isValve;
		corpse.IsFemale = cit.IsFemale;
		corpse.CitizenModelKey = cit.Key;
		corpse.JacketKey = jk;
		corpse.PantsKey = pk;
		corpse.RpName = ZAppearanceDatabase.RandomRpName( isValve ? cit.IsFemale : null );
		corpse.DeathCause = wildWest ? "Gunshot wounds to the head" : "Multiple stab wounds";
		corpse.DeathTime = Time.Now - Game.Random.Float( 40f, 140f );
		corpse.BulletWounds = wildWest ? 4 : 0;
		corpse.StabWounds = wildWest ? 0 : 5;
		corpse.Blood = 1400f;
		corpse.FountainPulse = 0f;
		corpse.OutfitId = preset.Id;
		corpse.ForensicReport = corpse.GetForensicText();
		corpse.Loot.Add( new ZLootItem { Kind = "weapon", Id = "weapon_bandage_sh", DisplayName = "Bandage", Amount = 1, MedPool = 40f } );
		corpse.HasLoot = true;
		corpse.AttachImpactRelays();

		go.NetworkSpawn( true, null );
		ZFakeRagdoll.GuardCrazyPhysics( mp );
		ZBloodSystem.DripBlood( scene, pos + Vector3.Up * 12f, Vector3.Down * 120f, true, worldOnly: true );
		RegisterCorpse( corpse );
		return corpse;
	}

	private void Server_OnFixedUpdate()
	{
		if ( Networking.IsHost && Physics.IsValid() )
		{
			ZFakeRagdoll.GuardCrazyPhysics( Physics );
			// Keep disabled Head1 physics body tucked tightly onto live Neck1 when HeadExploded so it never dangles away
			if ( HeadExploded )
			{
				var headRb = GetBoneBody( "head" );
				var spineRb = GetBoneBody( "spine_2" ) ?? GetBoneBody( "ValveBiped.Bip01_Spine2" );
				if ( headRb.IsValid() && headRb.PhysicsBody is { } hPb )
				{
					Vector3 tuckPos;
					if ( TryComputeNonOverriddenNeckWorld( out var baseNeck ) )
						tuckPos = baseNeck.Position;
					else if ( spineRb.IsValid() && spineRb.PhysicsBody is { } sPb && ZFakeRagdoll.IsFinite( sPb.Position ) )
						tuckPos = sPb.Position + (IsValveModel ? sPb.Rotation.Forward : Vector3.Up) * 11f;
					else
						tuckPos = hPb.Position;

					if ( ZFakeRagdoll.IsFinite( tuckPos ) && hPb.Position.DistanceSquared( tuckPos ) > 4f )
					{
						hPb.Position = tuckPos;
						headRb.WorldPosition = tuckPos;
						hPb.Velocity = spineRb.IsValid() && spineRb.PhysicsBody is { } sp && ZFakeRagdoll.IsFinite( sp.Velocity ) ? sp.Velocity : Vector3.Zero;
						hPb.AngularVelocity = Vector3.Zero;
					}
				}
			}
		}
	}

	private void Server_OnUpdate( float now, float dt, bool canResidualBleed )
	{
		if ( !Networking.IsHost || !Physics.IsValid() ) return;

		// Rigor mortis death spasms (sv_brainfuck.lua:93-105: subtle mass-scaled tremor, never dislocates limbs!)
		if ( _spasmUntil > now && now >= _nextSpasm )
		{
			_nextSpasm = now + Game.Random.Float( 0.08f, 0.22f );
			float fade = Math.Clamp( (_spasmUntil - now) / 7f, 0.1f, 1f );
			var center = GetCenter();
			foreach ( var part in Physics.Bodies )
			{
				if ( !part.Component.IsValid() || Game.Random.Float() >= 0.35f ) continue;
				var pb = part.Component.PhysicsBody;
				if ( pb is null || !float.IsFinite( pb.Mass ) || pb.Mass <= 0.15f ) continue;
				if ( !ZFakeRagdoll.IsFinite( pb.Position ) || pb.Position.DistanceSquared( center ) > 46f * 46f ) continue;
				if ( pb.Velocity.LengthSquared > 120f * 120f ) continue;
				float scale = MathF.Min( pb.Mass, 6f ) * 12f * fade;
				var imp = ZFakeRagdoll.ClampLen( Vector3.Random * scale, 95f );
				if ( ZFakeRagdoll.IsFinite( imp ) )
				{
					pb.Sleeping = false;
					pb.ApplyImpulse( imp );
				}
			}
		}

		// Host drains residual blood & gently decays synced Bleed for forensics
		if ( canResidualBleed && now >= _nextDrip )
		{
			_nextDrip = now + (HeadExploded ? 0.35f : Game.Random.Float( 1.2f, 2.8f ));
			Blood = MathF.Max( 0f, Blood - (HeadExploded ? 80f : 40f) );
		}
		if ( Bleed > 0f )
			Bleed = MathF.Max( 0f, Bleed - dt * (Blood > 1800f ? 0.12f : 0.45f) );
	}

	public string GetForensicText()
	{
		if ( CantCheckPulse ) return "The armor is too thick to feel the pulse.";
		if ( HeadExploded ) return "I don't think I need to check their vitals. (Severe cranial trauma.)";
		float age = MathF.Max( 0f, Time.Now - DeathTime );
		string warmth = age < 60f ? "Body is still warm." : age <= 180f ? "Body is slightly warm." : "Body is cold (dead awhile).";
		string pallor = Blood < 3500f ? " Skin is pale." : "";
		string bleedText = Bleed > 10f ? " Bleeding profusely."
			: Bleed > 5f ? " Bleeding moderately."
			: Bleed > 0.5f ? " Bleeding slightly."
			: "";
		var w = new List<string>();
		if ( BulletWounds > 0 ) w.Add( $"{BulletWounds} gunshot" );
		if ( StabWounds > 0 ) w.Add( $"{StabWounds} stab" );
		if ( SlashWounds > 0 ) w.Add( $"{SlashWounds} slash" );
		if ( Bruises > 0 ) w.Add( $"{Bruises} blunt" );
		if ( Burns > 0 ) w.Add( "burns" );
		if ( ExplosionWounds > 0 ) w.Add( "blast" );
		string ws = w.Count > 0 ? $" Wounds: {string.Join( ", ", w )}." : "";
		return $"No pulse. {warmth}{pallor}{bleedText}{ws}";
	}

	private void Server_OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost ) return;
		WakePhysics();
		var hitPos = ZFakeRagdoll.IsFinite( damage.Position ) ? damage.Position : GetCenter();
		var origPos = ZFakeRagdoll.IsFinite( damage.Origin ) ? damage.Origin : hitPos;
		var rawImp = damage.Impulse ?? (Vector3.Direction( origPos, hitPos ) * 2400f);
		var safeImp = ZFakeRagdoll.IsFinite( rawImp ) ? ZFakeRagdoll.ClampLen( rawImp, 6000f ) : Vector3.Zero;

		// Record post-mortem wounds for forensics (#169)
		if ( float.IsFinite( damage.Damage ) && damage.Damage > 1f )
		{
			if ( damage.Tags.Contains( "bullet" ) || damage.Tags.Contains( "buckshot" ) || damage.Tags.Contains( "sniper" ) )
				BulletWounds++;
			else if ( damage.Tags.Contains( "stab" ) )
				StabWounds++;
			else if ( damage.Tags.Contains( "slash" ) )
				SlashWounds++;
			else if ( damage.Tags.Contains( "burn" ) )
				Burns++;
			else if ( damage.Tags.Contains( "blast" ) )
				ExplosionWounds++;
			else
				Bruises++;
		}

		if ( Physics.IsValid() && safeImp.LengthSquared > 1e-4f )
		{
			Rigidbody bestRb = null;
			float bestDist2 = 36f * 36f;
			foreach ( var b in Physics.Bodies )
			{
				if ( !b.Component.IsValid() ) continue;
				float d2 = b.Component.WorldPosition.DistanceSquared( hitPos );
				if ( d2 < bestDist2 )
				{
					bestDist2 = d2;
					bestRb = b.Component;
				}
			}
			if ( bestRb.IsValid() && !bestRb.Tags.Has( "noclip" ) && !(bestRb.MassOverride > 0f && bestRb.MassOverride <= 0.15f) )
			{
				if ( bestRb.PhysicsBody is { } pb )
				{
					pb.Sleeping = false;
					float maxBoneImp = Math.Clamp( (float.IsFinite( pb.Mass ) ? pb.Mass : 5f) * 120f, 80f, 1600f );
					bestRb.ApplyImpulseAt( hitPos, ZFakeRagdoll.ClampLen( safeImp, maxBoneImp ) );
				}
				else
				{
					bestRb.ApplyImpulseAt( hitPos, ZFakeRagdoll.ClampLen( safeImp, 800f ) );
				}
			}
		}

		// Post-mortem cranial obliteration (exact headgib/init_sv.lua parity)
		if ( !HeadExploded && float.IsFinite( damage.Damage ) && damage.Damage > 0f )
		{
			if ( TryGetLiveBoneWorld( IsValveModel ? "ValveBiped.Bip01_Head1" : "head", out var headTx )
				&& headTx.Position.DistanceSquared( hitPos ) < 11f * 11f )
			{
				_postMortemHeadDmg += damage.Damage;
				if ( _postMortemHeadDmg > 100f )
				{
					HeadExploded = true;
					IdentityHidden = true;
					RpName = "Beheaded body";
					DisableBonePhysics( "ValveBiped.Bip01_Head1", "head" );
					PopHeadAndFaceArmorOnHeadGib( headTx.Position );
					FountainPulse = Math.Max( FountainPulse, Blood > 500f ? 35f : 0f );
					TriggerHeadExplosionFxRpc( GetNeckTransform().Position, safeImp.LengthSquared > 1f ? safeImp * 0.4f : Vector3.Up * 800f, true );
				}
			}
		}

		ForensicReport = GetForensicText();
		if ( !damage.Tags.Contains( "burn" ) && Blood > 100f )
		{
			var hitDir = safeImp.LengthSquared > 1e-4f
				? safeImp.Normal
				: Vector3.Direction( origPos, hitPos );
			if ( !ZFakeRagdoll.IsFinite( hitDir ) || hitDir.LengthSquared < 1e-4f )
				hitDir = Vector3.Up;
			float sprayDmg = float.IsFinite( damage.Damage ) ? Math.Clamp( damage.Damage, 10f, 65f ) : 20f;
			BroadcastBloodImpactSprayRpc( hitPos, hitDir, sprayDmg );
		}
		BroadcastBloodDripRpc( hitPos, Vector3.Random * 140f, false );
	}
}
