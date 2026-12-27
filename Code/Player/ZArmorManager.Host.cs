namespace ZCity;

public sealed partial class ZArmorManager
{
	private static bool ArmorCoversFace( ZArmorDef d ) => d?.CoversFace ?? false;
	private static bool ArmorCoversPelvis( ZArmorDef d ) => d?.CoversPelvis ?? false;
	private static bool ArmorCoversNeck( ZArmorDef d ) => d?.CoversNeck ?? false;
	private static bool ArmorCoversArms( ZArmorDef d ) => d?.CoversArms ?? false;
	private static bool ArmorCoversLegs( ZArmorDef d ) => d?.CoversLegs ?? false;
	private static bool CanMaskHoldVomit( string id ) => id is "gasmask1" or "mask1" or "mask2";
	private static float GetSidePlateProtection( ZArmorDef d ) => d?.SideProtection ?? 0f;
	private static ZPlayerClassId? GetArmorWhitelistClass( ZArmorDef d ) => d?.WhitelistClass;
	private static ZArmorSlot[] GetRestrictedSlots( ZArmorDef d ) => d?.RestrictedSlots ?? Array.Empty<ZArmorSlot>();

	private static bool SlotsConflict( ZArmorDef defA, ZArmorDef defB )
	{
		if ( defA is null || defB is null || defA.Slot == defB.Slot ) return false;
		foreach ( var r in GetRestrictedSlots( defA ) )
			if ( r == defB.Slot ) return true;
		foreach ( var r in GetRestrictedSlots( defB ) )
			if ( r == defA.Slot ) return true;
		return false;
	}

	public void ClearAll()
	{
		if ( !Networking.IsHost ) return;
		_nvgFlipSeq++;
		HeadId = FaceId = EyesId = EarsId = TorsoId = BackpackId = "";
		HeadDur = FaceDur = EyesDur = EarsDur = TorsoDur = BackpackDur = 0f;
		NvgActive = false;
		FaceVomited = false;
		if ( Player?.Organism is not null )
			Player.Organism.MaskVomited = false;
		ArmorRevision++;
		Player?.RebuildClothing();
	}

	public bool Equip( string armorId, float? durability = null, bool dropExisting = false, bool vomited = false )
	{
		if ( !Networking.IsHost ) return false;
		var def = ZArmorDatabase.Get( armorId );
		if ( def is null ) return false;

		bool isSandbox = ZGameManager.Current?.ModeId == ZGameModeId.Sandbox;
		if ( !isSandbox && Player is not null )
		{
			// Class armor restrictions (sh_headcrabzombie.lua:157-164, sh_furry.lua:99)
			if ( Player.PlayerClass == ZPlayerClassId.HeadcrabZombie && !def.IsInbuilt && def.Slot is ZArmorSlot.Head or ZArmorSlot.Face )
				return false;
			if ( Player.PlayerClass == ZPlayerClassId.Furry && !def.IsInbuilt )
				return false;
			var wl = GetArmorWhitelistClass( def );
			if ( wl.HasValue && Player.PlayerClass != wl.Value )
				return false;
		}

		// Protect inbuilt armor from being overwritten by external pickups in round-based modes
		string prevId = GetSlotId( def.Slot );
		float prevDur = GetSlotDur( def.Slot );
		var prevDef = ZArmorDatabase.Get( prevId );
		if ( !isSandbox && prevDef is { IsInbuilt: true } && !def.IsInbuilt )
			return false;

		// Check cross-slot restrictions in both directions (sv_equipment.lua:54-60, 128-140)
		var conflicts = new List<ZArmorSlot>();
		foreach ( ZArmorSlot otherSlot in Enum.GetValues<ZArmorSlot>() )
		{
			if ( otherSlot == def.Slot ) continue;
			string otherId = GetSlotId( otherSlot );
			var otherDef = ZArmorDatabase.Get( otherId );
			if ( !SlotsConflict( def, otherDef ) ) continue;
			if ( !isSandbox && otherDef is { IsInbuilt: true } && !def.IsInbuilt )
				return false;
			conflicts.Add( otherSlot );
		}

		// Drop/clear conflicting slots
		foreach ( var cSlot in conflicts )
		{
			string cId = GetSlotId( cSlot );
			float cDur = GetSlotDur( cSlot );
			var cDef = ZArmorDatabase.Get( cId );
			SetSlot( cSlot, "", 0f );
			if ( cSlot == ZArmorSlot.Eyes ) { _nvgFlipSeq++; NvgActive = false; }
			if ( cSlot == ZArmorSlot.Face )
			{
				bool cVomited = FaceVomited || (Player?.Organism?.MaskVomited == true);
				FaceVomited = false;
				if ( Player?.Organism is not null ) Player.Organism.MaskVomited = false;
				if ( dropExisting && cDef is not null && !cDef.NoDrop )
					SpawnDroppedArmor( cId, cDur, cVomited );
			}
			else if ( dropExisting && cDef is not null && !cDef.NoDrop )
			{
				SpawnDroppedArmor( cId, cDur, false );
			}
		}

		bool prevVomited = def.Slot == ZArmorSlot.Face && (FaceVomited || (Player?.Organism?.MaskVomited == true));
		if ( dropExisting && prevDef is not null && !prevDef.NoDrop )
			SpawnDroppedArmor( prevId, prevDur, prevVomited );

		float dur = durability.HasValue
			? Math.Clamp( durability.Value, 0f, def.DurabilityMax )
			: def.DurabilityMax;
		SetSlot( def.Slot, def.Id, dur );

		if ( def.Slot == ZArmorSlot.Eyes && (!def.IsNvg || dur <= 0.1f) )
		{
			_nvgFlipSeq++;
			NvgActive = false;
		}
		if ( def.Slot == ZArmorSlot.Face )
		{
			bool nextVomited = vomited && CanMaskHoldVomit( def.Id );
			FaceVomited = nextVomited;
			if ( Player?.Organism is not null )
				Player.Organism.MaskVomited = nextVomited;
		}

		if ( !def.IsInbuilt && Player?.BodyRenderer.IsValid() == true )
			BroadcastArmorSoundRpc( ZGModAssets.SndDisguise, SoundPos, 0.65f, Game.Random.Float( 0.90f, 1.10f ), ZSounds.GunFoley );

		ArmorRevision++;
		Player?.RebuildClothing();
		return true;
	}

	private void SpawnDroppedArmor( string id, float dur, bool vomited = false )
	{
		if ( Player is null || string.IsNullOrEmpty( id ) ) return;
		var eye = Player.GetEyeTransform();
		var spawnPos = eye.Position + eye.Forward * 24f;
		if ( Scene.IsValid() )
		{
			var tr = Scene.Trace.Ray( eye.Position, spawnPos )
				.IgnoreGameObjectHierarchy( Player.GameObject )
				.WithoutTags( "player", "ragdoll", "pickup", "effect", "trigger", "weapon", "localweapon" )
				.Run();
			if ( tr.Hit )
				spawnPos = tr.HitPosition + tr.Normal * 6f;
		}
		// Pass a tiny positive sentinel for broken (0 dur) armor so SpawnArmor does not repair it to DurabilityMax.
		float dropDur = dur > 0.01f ? dur : 0.01f;
		ZWorldPickup.SpawnArmor( Scene, id, dropDur, spawnPos, eye.Forward * 150f + Player.GetVelocity(), vomited );
	}

	public void DropSlot( ZArmorSlot slot, bool spawnPickup = true )
	{
		if ( !Networking.IsHost ) return;
		if ( spawnPickup && Time.Now < _nextDropTime ) return;
		string id = GetSlotId( slot );
		float dur = GetSlotDur( slot );
		if ( string.IsNullOrEmpty( id ) ) return;
		var def = ZArmorDatabase.Get( id );
		if ( def is { NoDrop: true } ) return;

		if ( spawnPickup ) _nextDropTime = Time.Now + 0.35f;

		bool wasVomited = slot == ZArmorSlot.Face && (FaceVomited || (Player?.Organism?.MaskVomited == true));
		SetSlot( slot, "", 0f );
		if ( slot == ZArmorSlot.Eyes )
		{
			_nvgFlipSeq++;
			NvgActive = false;
		}
		if ( slot == ZArmorSlot.Face )
		{
			FaceVomited = false;
			if ( Player?.Organism is not null )
				Player.Organism.MaskVomited = false;
		}

		BroadcastArmorSoundRpc( ZGModAssets.SndDisguise, SoundPos, 0.65f, Game.Random.Float( 0.90f, 1.10f ), ZSounds.GunFoley );
		if ( spawnPickup )
			Player?.AddCameraPunchRpc( new Angles( 1f, -2f, 1f ) );

		ArmorRevision++;
		Player?.RebuildClothing();

		if ( spawnPickup ) SpawnDroppedArmor( id, dur, wasVomited );
	}

	public void ToggleNvg()
	{
		if ( !Networking.IsHost || !HasNvg ) return;
		if ( Time.Now < _nextNvgToggle ) return;
		if ( Player?.Organism is { Alive: false } || Player?.Organism?.Otrub == true ) return;
		if ( !NvgActive && EyesDur <= 0.1f )
		{
			Player?.Notify( "NVG optics are shattered.", ZNotifyTone.Warn, 2.5f );
			return;
		}
		_nextNvgToggle = Time.Now + 1.0f;

		if ( NvgActive )
		{
			_nvgFlipSeq++;
			NvgActive = false;
			Player?.AddCameraPunchRpc( new Angles( -2f, -1f, 2f ) );
			BroadcastArmorSoundRpc( SndNvgEquipOff, SoundPos, 0.65f, 1f, ZSounds.SafetyClick );
		}
		else
		{
			int seq = ++_nvgFlipSeq;
			Player?.AddCameraPunchRpc( new Angles( 1f, 1f, -2f ) );
			BroadcastArmorSoundRpc( SndNvgEquipOn, SoundPos, 0.65f, 1f, ZSounds.SafetyClick );
			_ = ActivateNvgDelayedAsync( seq );
		}
	}

	private async Task ActivateNvgDelayedAsync( int seq )
	{
		await Task.DelaySeconds( 0.5f );
		if ( !IsValid || !Networking.IsHost || _nvgFlipSeq != seq || !HasNvg || EyesDur <= 0.1f ) return;
		if ( Player?.Organism is { Alive: false } || Player?.Organism?.Otrub == true ) return;
		NvgActive = true;

		await Task.DelaySeconds( 0.1f );
		if ( !IsValid || !Networking.IsHost || _nvgFlipSeq != seq || !NvgActive ) return;
		BroadcastArmorSoundRpc( ZGModAssets.SndNvgToggle, SoundPos, 0.7f, 1f, ZSounds.SafetyClick );
	}

	private void SetSlot( ZArmorSlot slot, string id, float dur )
	{
		switch ( slot )
		{
			case ZArmorSlot.Head: HeadId = id; HeadDur = dur; break;
			case ZArmorSlot.Face: FaceId = id; FaceDur = dur; break;
			case ZArmorSlot.Eyes: EyesId = id; EyesDur = dur; break;
			case ZArmorSlot.Ears: EarsId = id; EarsDur = dur; break;
			case ZArmorSlot.Torso: TorsoId = id; TorsoDur = dur; break;
			case ZArmorSlot.Backpack: BackpackId = id; BackpackDur = dur; break;
		}
	}

	public ZArmorSlot? PickBestArmorSlot( ZHitGroup hg, out ZArmorDef bestDef, out float bestDur, out float bestDurMul )
		=> PickBestArmorSlot( hg, Vector3.Zero, Vector3.Zero, Vector3.Zero, out bestDef, out bestDur, out bestDurMul, out _, null );

	public ZArmorSlot? PickBestArmorSlot( ZHitGroup hg, Vector3 hitDirWorld, Vector3 headForward, Vector3 torsoForward, out ZArmorDef bestDef, out float bestDur, out float bestDurMul, out float effectiveProt, Vector3? hitPos = null )
	{
		ZArmorSlot? bestSlot = null;
		ZArmorDef foundDef = null;
		float foundDur = 0f;
		float foundDurMul = 0f;
		float bestEffProt = 0f;

		bool hasDir = hitDirWorld.LengthSquared > 0.001f;
		Vector3 dirNorm = hasDir ? hitDirWorld.Normal : Vector3.Zero;
		bool hasHeadDir = hasDir && headForward.LengthSquared > 0.001f;
		float headDot = hasHeadDir ? Vector3.Dot( dirNorm, headForward.Normal ) : 0f;
		bool hasTorsoDir = hasDir && torsoForward.LengthSquared > 0.001f;
		float torsoDot = hasTorsoDir ? Vector3.Dot( dirNorm, torsoForward.Normal ) : 1f;
		bool lowerFaceHit = false;
		if ( hg == ZHitGroup.Head && hitPos.HasValue && Player.IsValid()
			&& ZBallistics.TryGetVictimSkullCenter( Player, Player.Fake?.IsFaked == true, out var sc, out var nc ) )
		{
			var headUp = (sc - nc).LengthSquared > 0.25f ? (sc - nc).Normal : Vector3.Up;
			float relUp = Vector3.Dot( hitPos.Value - sc, headUp );
			// Open-face helmets sit above the brow; hits below the brow from front/oblique angles strike exposed face/jaw
			lowerFaceHit = relUp < -1.2f && (!hasHeadDir || headDot < 0.35f);
		}

		void Consider( ZArmorSlot candidate, bool requirePelvis = false, bool requireNeck = false, bool requireArms = false, bool requireLegs = false )
		{
			var d = ZArmorDatabase.Get( GetSlotId( candidate ) );
			if ( d is null || d.Protection <= 0f ) return;
			if ( requirePelvis && !ArmorCoversPelvis( d ) ) return;
			if ( requireNeck && !ArmorCoversNeck( d ) ) return;
			if ( requireArms && !ArmorCoversArms( d ) ) return;
			if ( requireLegs && !ArmorCoversLegs( d ) ) return;

			// Head vs Face directional & height split: open-face helmets don't cover face/jaw; face masks don't cover back of head
			if ( hg == ZHitGroup.Head )
			{
				if ( candidate == ZArmorSlot.Head && !ArmorCoversFace( d ) && (lowerFaceHit || (hasHeadDir && headDot < -0.25f)) ) return;
				if ( candidate is ZArmorSlot.Face or ZArmorSlot.Eyes && hasHeadDir && headDot > 0.25f ) return;
			}

			float dur = GetSlotDur( candidate );
			if ( dur <= 0.1f ) return;
			float dm = Math.Clamp( dur / Math.Max( d.DurabilityMax - d.DurabilityWarranty, 1f ), 0f, 1f );
			float plateProt = d.Protection;
			if ( candidate == ZArmorSlot.Torso && hasTorsoDir && MathF.Abs( torsoDot ) < 0.45f )
			{
				float sideProt = GetSidePlateProtection( d );
				if ( sideProt > 0f ) plateProt = sideProt;
			}
			float eff = plateProt * dm;
			if ( bestSlot is null || eff > bestEffProt )
			{
				bestSlot = candidate;
				foundDef = d;
				foundDur = dur;
				foundDurMul = dm;
				bestEffProt = eff;
			}
		}

		switch ( hg )
		{
			case ZHitGroup.Head:
				Consider( ZArmorSlot.Head );
				Consider( ZArmorSlot.Face );
				Consider( ZArmorSlot.Eyes );
				Consider( ZArmorSlot.Ears );
				break;
			case ZHitGroup.Neck:
				Consider( ZArmorSlot.Torso, requireNeck: true );
				break;
			case ZHitGroup.Chest:
			case ZHitGroup.Stomach:
				Consider( ZArmorSlot.Torso );
				Consider( ZArmorSlot.Backpack );
				break;
			case ZHitGroup.Pelvis:
				Consider( ZArmorSlot.Torso, requirePelvis: true );
				break;
			case ZHitGroup.LeftArm:
			case ZHitGroup.RightArm:
				Consider( ZArmorSlot.Torso, requireArms: true );
				break;
			case ZHitGroup.LeftLeg:
			case ZHitGroup.RightLeg:
				Consider( ZArmorSlot.Torso, requireLegs: true );
				break;
		}

		bestDef = foundDef;
		bestDur = foundDur;
		bestDurMul = foundDurMul;
		effectiveProt = bestEffProt;
		return bestSlot;
	}

	public ZArmorHitResult EvaluateHit( ZHitGroup hg, float penetration, ZDamageType type, out float dmgScale, out float forceScale, out float penScale, out bool helmetPunch )
		=> EvaluateHit( hg, penetration, type, Vector3.Zero, out dmgScale, out forceScale, out penScale, out helmetPunch, null );

	public ZArmorHitResult EvaluateHit( ZHitGroup hg, float penetration, ZDamageType type, Vector3 hitDirWorld, out float dmgScale, out float forceScale, out float penScale, out bool helmetPunch, Vector3? hitPos = null )
	{
		dmgScale = 1f; forceScale = 1f; penScale = 1f; helmetPunch = false;
		Vector3 headFwd = Player is not null
			? (ZBallistics.TryGetActiveRewoundFacing( Player, out var rwHeadFwd, out _ ) ? rwHeadFwd : Player.GetEyeTransform().Forward)
			: Vector3.Zero;
		Vector3 torsoFwd = Player is not null
			? (ZBallistics.TryGetActiveRewoundFacing( Player, out _, out var rwTorsoFwd ) ? rwTorsoFwd : Rotation.FromYaw( Player.SyncedEyeAngles.yaw ).Forward)
			: Vector3.Zero;

		var slot = PickBestArmorSlot( hg, hitDirWorld, headFwd, torsoFwd, out var def, out float dur, out float durMul, out float effProt, hitPos );
		if ( slot is null || def is null ) return ZArmorHitResult.None;

		float effPen = Math.Max( penetration, 0f );
		float effPdm = Math.Min( def.ProtectionDamageMul * (2f - durMul), 1f );
		float effPenDm = Math.Min( def.PenetratedDamageMul * (2f - durMul), 1f );
		float prot = effProt - effPen;

		bool ballistic = type.HasFlag( ZDamageType.Bullet ) || type.HasFlag( ZDamageType.Buckshot ) || type.HasFlag( ZDamageType.Sniper );
		if ( def.NeedPunch && ballistic )
			helmetPunch = true;

		// Degrade durability (sh_equipment.lua:274 — exact 1.0x ballistic wear on Bullet/Buckshot/Sniper + Slash, not Blast)
		if ( Networking.IsHost && (ballistic || type.HasFlag( ZDamageType.Slash )) )
		{
			float prevDur = dur;
			dur = Math.Max( 0f, dur - effPen * def.BallisticMaterial );
			SetSlot( slot.Value, def.Id, dur );
			if ( prevDur > 0.1f && dur <= 0.1f )
			{
				if ( slot.Value == ZArmorSlot.Eyes )
				{
					_nvgFlipSeq++;
					NvgActive = false;
				}
				if ( def.Id.Equals( "protovisor", StringComparison.OrdinalIgnoreCase ) )
				{
					BroadcastArmorSoundRpc( SndVisorShatter, SoundPos, 0.8f, 1f, ZSounds.ImpactMetal );
					Player?.Notify( "Your visor shattered!", ZNotifyTone.Danger, 3.5f );
				}
				else
				{
					Player?.Notify( $"Your {def.Name} broke!", ZNotifyTone.Warn, 3f );
				}
			}
		}

		if ( prot < 0f )
		{
			dmgScale = effPenDm;
			forceScale = effPenDm;
			penScale = effPenDm;
			return ZArmorHitResult.Penetrated;
		}

		dmgScale = effPdm;
		forceScale = effPdm;
		penScale = 0.05f;
		return ZArmorHitResult.Stopped;
	}

	public void ExportToLoot( List<ZLootItem> loot )
	{
		if ( !Networking.IsHost || loot is null ) return;
		bool faceVomited = FaceVomited || (Player?.Organism?.MaskVomited == true);
		foreach ( var (slot, def, dur) in GetEquipped() )
		{
			if ( def.NoDrop ) continue;
			loot.Add( new ZLootItem
			{
				Kind = "armor",
				Id = def.Id,
				DisplayName = def.Name,
				Amount = 1,
				Durability = dur,
				Vomited = slot == ZArmorSlot.Face && faceVomited
			} );
		}
		ClearAll();
	}
}
