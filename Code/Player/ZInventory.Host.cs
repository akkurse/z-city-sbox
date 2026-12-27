namespace ZCity;

public sealed partial class ZInventory
{
	private static readonly string[] EftAttachSounds =
	[
		"mount://gmod/sound/arc9_eft_shared/weap_bolt_catch.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_ar_pickup.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_bolt_out.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_dmr_pickup.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_dmr_use.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_pump_drop.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_rifle_pickup.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_rifle_drop.ogg.vsnd",
		"mount://gmod/sound/arc9_eft_shared/weap_rifle_use.ogg.vsnd"
	];

	private const string SndFireSelect = "mount://gmod/sound/weapons/ump45/ump45_fireselect.wav.vsnd";
	private const string SndAmmoTake = "mount://gmod/sound/snd_jack_hmcd_ammotake.wav.vsnd";
	private int _lastPushedItemsHash = int.MinValue;
	private int _lastPushedAmmoHash = int.MinValue;

	private void BroadcastAttachFoley()
	{
		if ( !Networking.IsHost ) return;
		var pos = Player is not null ? Player.GetEyeTransform().Position : WorldPosition + Vector3.Up * 48f;
		string snd = EftAttachSounds[Game.Random.Int( 0, EftAttachSounds.Length - 1 )];
		BroadcastInventorySoundRpc( snd, pos, 0.45f, Game.Random.Float( 0.95f, 1.05f ), ZSounds.SafetyClick );
	}

	private void BroadcastFireSelectClick()
	{
		if ( !Networking.IsHost ) return;
		var pos = Player is not null ? Player.GetEyeTransform().Position : WorldPosition + Vector3.Up * 48f;
		BroadcastInventorySoundRpc( SndFireSelect, pos, 0.6f, Game.Random.Float( 0.96f, 1.04f ), ZSounds.SafetyClick );
	}

	private void EnsureHandsAtZero()
	{
		if ( Items.Count == 0 )
		{
			Items.Add( ZWeaponItem.Create( "weapon_hands_sh" ) );
			ActiveIndex = 0;
			return;
		}
		if ( Items[0] is null || Items[0].WeaponId != "weapon_hands_sh" )
		{
			int existingIdx = Items.FindIndex( i => i?.WeaponId == "weapon_hands_sh" );
			if ( existingIdx > 0 )
			{
				var hands = Items[existingIdx];
				Items.RemoveAt( existingIdx );
				Items.Insert( 0, hands );
				if ( ActiveIndex == existingIdx ) ActiveIndex = 0;
				else if ( ActiveIndex >= 0 && ActiveIndex < existingIdx ) ActiveIndex++;
			}
			else
			{
				Items.Insert( 0, ZWeaponItem.Create( "weapon_hands_sh" ) );
				if ( ActiveIndex >= 0 ) ActiveIndex++;
			}
		}
		for ( int i = Items.Count - 1; i >= 1; i-- )
		{
			if ( Items[i] is null || Items[i].WeaponId == "weapon_hands_sh" )
			{
				Items.RemoveAt( i );
				if ( i < ActiveIndex ) ActiveIndex--;
				else if ( i == ActiveIndex ) ActiveIndex = 0;
			}
		}
	}

	// Structural fingerprints: full inventory JSON only changes when non-hot fields (weapon list, attachments, ammo reserve,
	// fire mode, item stacks, medicine sub-pools) actually change. Per-shot clip/chamber/drum updates ride the compact
	// SyncedActive* fields above instead of re-sending kilobytes of JSON to every client on every trigger pull.
	private static int ComputeItemsStructuralHash( List<ZWeaponItem> items )
	{
		unchecked
		{
			uint h = 2166136261u;
			void Mix( int v ) { h ^= (uint)v; h *= 16777619u; }
			void MixStr( string s )
			{
				if ( s is null ) { Mix( -1 ); return; }
				Mix( s.Length );
				for ( int i = 0; i < s.Length; i++ ) Mix( s[i] );
			}
			Mix( items.Count );
			for ( int i = 0; i < items.Count; i++ )
			{
				var it = items[i];
				if ( it is null ) { Mix( -2 ); continue; }
				MixStr( it.WeaponId );
				Mix( (int)it.FireMode );
				Mix( it.Suppressed ? 1 : 0 );
				Mix( it.HasLaser ? 1 : 0 );
				Mix( it.LaserToggle );
				Mix( it.HasOptic ? 1 : 0 );
				Mix( it.HasGrip ? 1 : 0 );
				MixStr( it.OpticId );
				MixStr( it.BarrelId );
				MixStr( it.GripId );
				MixStr( it.LaserId );
				MixStr( it.MagwellId );
				Mix( BitConverter.SingleToInt32Bits( it.MedSub1 ) );
				Mix( BitConverter.SingleToInt32Bits( it.MedSub2 ) );
				Mix( BitConverter.SingleToInt32Bits( it.MedSub3 ) );
				Mix( BitConverter.SingleToInt32Bits( it.MedSub4 ) );
				Mix( it.MedMode );
				Mix( (int)it.BloodBagType );
				Mix( it.StackCount );
				Mix( it.Drum is null ? -1 : it.Drum.Length );
				Mix( it.DrumRolled ? 1 : 0 );
				Mix( it.CurarePoisoned ? 1 : 0 );
				Mix( BitConverter.SingleToInt32Bits( it.KcnPotency ) );
				Mix( it.IedPlanted ? 1 : 0 );
				Mix( it.PlantedEntityId.GetHashCode() );
				Mix( it.ModeFlag );
			}
			return (int)h;
		}
	}

	private static int ComputeAmmoHash( Dictionary<string, int> ammo )
	{
		unchecked
		{
			uint h = 2166136261u;
			void Mix( int v ) { h ^= (uint)v; h *= 16777619u; }
			Mix( ammo.Count );
			foreach ( var kv in ammo )
			{
				string k = kv.Key ?? "";
				Mix( k.Length );
				for ( int i = 0; i < k.Length; i++ ) Mix( k[i] );
				Mix( kv.Value );
			}
			return (int)h;
		}
	}

	public void PushSync()
	{
		if ( !Networking.IsHost ) return;
		EnsureHandsAtZero();
		int oldActiveIndex = ActiveIndex;
		ActiveIndex = Math.Clamp( ActiveIndex, 0, Items.Count - 1 );
		var cur = Items[ActiveIndex];
		var curDef = ZWeaponDatabase.Get( cur.WeaponId );
		bool integralSup = curDef?.Suppressed ?? false;

		string oldWeaponId = ActiveWeaponId;
		bool oldSup = ActiveSuppressed;
		string oldOptic = ActiveOpticId, oldBarrel = ActiveBarrelId, oldGrip = ActiveGripId, oldLaser = ActiveLaserId, oldMag = ActiveMagwellId;
		int oldToggle = ActiveLaserToggle;
		bool oldLaserOn = ActiveLaserOn;

		ActiveWeaponId = cur.WeaponId;
		ActiveSuppressed = cur.Suppressed || !string.IsNullOrEmpty( cur.BarrelId );
		ActiveOpticId = !string.IsNullOrEmpty( cur.OpticId ) ? cur.OpticId : "";
		ActiveBarrelId = !string.IsNullOrEmpty( cur.BarrelId )
			? cur.BarrelId
			: (cur.Suppressed && !integralSup ? DefaultBarrelFor( cur.WeaponId ) : "");
		ActiveGripId = !string.IsNullOrEmpty( cur.GripId ) ? cur.GripId : (cur.HasGrip ? "grip1" : "");
		ActiveLaserId = !string.IsNullOrEmpty( cur.LaserId ) ? cur.LaserId : (cur.HasLaser ? "laser2" : "");
		ActiveMagwellId = !string.IsNullOrEmpty( cur.MagwellId ) ? cur.MagwellId : "";
		int effToggle = !string.IsNullOrEmpty( ActiveLaserId ) ? (cur.LaserToggle & 3) : 0;
		ActiveLaserToggle = effToggle;
		ActiveLaserOn = (effToggle & 1) != 0;

		bool changed = oldActiveIndex != ActiveIndex
			|| oldWeaponId != ActiveWeaponId || oldSup != ActiveSuppressed
			|| oldOptic != ActiveOpticId || oldBarrel != ActiveBarrelId || oldGrip != ActiveGripId
			|| oldLaser != ActiveLaserId || oldMag != ActiveMagwellId
			|| oldToggle != ActiveLaserToggle || oldLaserOn != ActiveLaserOn;

		if ( SyncedActiveClip != cur.Clip ) { SyncedActiveClip = cur.Clip; changed = true; }
		if ( SyncedActiveChambered != cur.Chambered ) { SyncedActiveChambered = cur.Chambered; changed = true; }
		if ( SyncedActiveMedPool != cur.MedPool ) { SyncedActiveMedPool = cur.MedPool; changed = true; }
		int drumLen = cur.Drum is { Length: > 0 } ? Math.Min( cur.Drum.Length, 12 ) : 0;
		int drumCode = 0;
		for ( int i = 0; i < drumLen; i++ )
		{
			int v = cur.Drum[i] == -1 ? 2 : (cur.Drum[i] != 0 ? 1 : 0);
			drumCode |= (v & 3) << (i * 2);
		}
		if ( SyncedActiveDrumLen != drumLen || SyncedActiveDrumCode != drumCode )
		{
			SyncedActiveDrumLen = drumLen;
			SyncedActiveDrumCode = drumCode;
			changed = true;
		}

		int itemsHash = ComputeItemsStructuralHash( Items );
		if ( _lastPushedItemsHash != itemsHash )
		{
			_lastPushedItemsHash = itemsHash;
			SyncedItemsJson = Json.Serialize( Items );
			changed = true;
		}
		int ammoHash = ComputeAmmoHash( Ammo );
		if ( _lastPushedAmmoHash != ammoHash )
		{
			_lastPushedAmmoHash = ammoHash;
			SyncedAmmoJson = Json.Serialize( Ammo );
			changed = true;
		}

		if ( changed )
			Revision++;
		_lastParsedRevision = Revision;
		if ( _lastNotifiedWeaponId != ActiveWeaponId || !ReferenceEquals( _lastNotifiedItem, cur ) )
		{
			_lastNotifiedWeaponId = ActiveWeaponId;
			_lastNotifiedItem = cur;
			Player?.Weapons?.OnActiveWeaponChanged();
		}
	}

	public bool ToggleWeaponLaser( int? itemIndex = null )
	{
		if ( !Networking.IsHost ) return false;
		EnsureHandsAtZero();
		int idx = itemIndex ?? ActiveIndex;
		if ( idx < 0 || idx >= Items.Count ) return false;
		var item = Items[idx];
		if ( item is null || (string.IsNullOrEmpty( item.LaserId ) && !item.HasLaser) ) return false;
		item.LaserToggle = (item.LaserToggle ^ 1) & 3;
		BroadcastFireSelectClick();
		PushSync();
		return true;
	}

	public bool ToggleWeaponFlashlight( int? itemIndex = null )
	{
		if ( !Networking.IsHost ) return false;
		EnsureHandsAtZero();
		int idx = itemIndex ?? ActiveIndex;
		if ( idx < 0 || idx >= Items.Count ) return false;
		var item = Items[idx];
		string lid = !string.IsNullOrEmpty( item?.LaserId ) ? item.LaserId : (item?.HasLaser == true ? "laser2" : "");
		if ( string.IsNullOrEmpty( lid ) ) return false;
		bool hasLight = (ZAttachmentExactData.TryGet( lid, out var lEx ) && lEx.SupportFlashlight)
			|| (ZGModCatalog.GetAttachment( lid )?.HasFlashlight ?? false);
		if ( !hasLight ) return false;

		item.LaserToggle = (item.LaserToggle ^ 2) & 3;
		BroadcastFireSelectClick();
		PushSync();
		return true;
	}

	private static bool CanFreelyMountAttachment()
	{
		return ZGameManager.Current?.IsAdminCaller() ?? (ZConVars.AdminToolsEnabled && (Rpc.Caller is null || Rpc.Caller == Connection.Host));
	}

	public bool MountAttachment( string attId, int? itemIndex = null, bool bypassSandboxGate = false )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( attId ) ) return false;
		if ( !bypassSandboxGate && !CanFreelyMountAttachment() )
		{
			Player?.ChatNotice( "Free attachment mounting is disabled on this server.", ZNotifyTone.Warn );
			return false;
		}
		if ( Player?.Organism is { LArmAmputated: true } or { RArmAmputated: true } )
		{
			Player?.ChatNotice( "Cannot modify attachments with a missing arm.", ZNotifyTone.Warn );
			return false;
		}
		EnsureHandsAtZero();
		int idx = itemIndex ?? ActiveIndex;
		if ( idx < 0 || idx >= Items.Count ) return false;
		var item = Items[idx];
		var def = ZWeaponDatabase.Get( item?.WeaponId );
		if ( item is null || def is not { IsFirearm: true } ) return false;
		if ( !IsAttachmentCompatible( def.Id, attId, out _ ) )
		{
			Player?.ChatNotice( "Attachment is incompatible with this weapon.", ZNotifyTone.Warn );
			return false;
		}
		if ( !ZWeaponItem.ApplyAttachmentId( item, attId ) ) return false;
		BroadcastAttachFoley();
		PushSync();
		return true;
	}

	public bool UnmountAttachment( string slot, int? itemIndex = null )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( slot ) ) return false;
		if ( Player?.Organism is { LArmAmputated: true } or { RArmAmputated: true } )
		{
			Player?.ChatNotice( "Cannot modify attachments with a missing arm.", ZNotifyTone.Warn );
			return false;
		}
		EnsureHandsAtZero();
		int idx = itemIndex ?? ActiveIndex;
		if ( idx < 0 || idx >= Items.Count ) return false;
		var item = Items[idx];
		var def = ZWeaponDatabase.Get( item?.WeaponId );
		if ( item is null || def is not { IsFirearm: true } ) return false;

		string key = slot.ToLowerInvariant();
		string curId = key switch
		{
			"sight" or "optic" => item.OpticId,
			"barrel" or "suppressor" => item.BarrelId,
			"grip" => item.GripId,
			"underbarrel" or "laser" => item.LaserId,
			"magwell" or "agsmag" => item.MagwellId,
			_ => ""
		};
		if ( IsCannotRemoveAttachment( def.Id, key, curId ) )
		{
			Player?.ChatNotice( "This attachment cannot be removed.", ZNotifyTone.Warn );
			return false;
		}

		switch ( key )
		{
			case "sight":
			case "optic":
				item.OpticId = "";
				item.HasOptic = def.HasOptic;
				break;
			case "barrel":
			case "suppressor":
				item.BarrelId = "";
				item.Suppressed = def.Suppressed;
				break;
			case "grip":
				item.GripId = "";
				item.HasGrip = false;
				break;
			case "underbarrel":
			case "laser":
				item.LaserId = "";
				item.HasLaser = false;
				item.LaserToggle = 0;
				break;
			case "magwell":
			case "agsmag":
				item.MagwellId = "";
				int maxClip = def.ClipSize;
				if ( item.Clip > maxClip )
				{
					int excess = item.Clip - maxClip;
					item.Clip = maxClip;
					if ( !string.IsNullOrEmpty( def.AmmoType ) ) AddAmmo( def.AmmoType, excess );
				}
				break;
			default:
				return false;
		}
		BroadcastAttachFoley();
		PushSync();
		return true;
	}

	public bool ToggleAttachment( int slot, int? itemIndex = null, bool bypassSandboxGate = false )
	{
		if ( !Networking.IsHost ) return false;
		EnsureHandsAtZero();
		int idx = itemIndex ?? ActiveIndex;
		if ( idx < 0 || idx >= Items.Count ) return false;
		var item = Items[idx];
		var def = ZWeaponDatabase.Get( item?.WeaponId );
		if ( item is null || def is not { IsFirearm: true } ) return false;

		// Slot 2 toggling an already-mounted laser doesn't remove/attach hardware (works one-handed & in all modes)
		if ( slot == 2 && (item.HasLaser || !string.IsNullOrEmpty( item.LaserId )) )
			return ToggleWeaponLaser( idx );

		if ( Player?.Organism is { LArmAmputated: true } or { RArmAmputated: true } )
		{
			Player?.ChatNotice( "Cannot modify attachments with a missing arm.", ZNotifyTone.Warn );
			return false;
		}

		bool canMountNew = bypassSandboxGate || CanFreelyMountAttachment();
		switch ( slot )
		{
			case 0:
				if ( !item.Suppressed )
				{
					if ( !canMountNew )
					{
						Player?.ChatNotice( "Free attachment mounting is disabled on this server.", ZNotifyTone.Warn );
						return false;
					}
					string bId = DefaultBarrelFor( def.Id );
					if ( !def.Suppressed && !IsAttachmentCompatible( def.Id, bId, out _ ) )
					{
						Player?.ChatNotice( "No suppressor mount on this weapon.", ZNotifyTone.Warn );
						return false;
					}
					item.Suppressed = true;
					item.BarrelId = !def.Suppressed ? bId : "";
				}
				else
				{
					if ( IsCannotRemoveAttachment( def.Id, "barrel", item.BarrelId ) ) return false;
					item.Suppressed = def.Suppressed;
					item.BarrelId = "";
				}
				BroadcastAttachFoley();
				break;
			case 1:
				bool hasOnlyIronSight = !string.IsNullOrEmpty( item.OpticId ) && item.OpticId.StartsWith( "ironsight", StringComparison.OrdinalIgnoreCase );
				if ( (string.IsNullOrEmpty( item.OpticId ) || hasOnlyIronSight) && !item.HasOptic )
				{
					if ( !canMountNew )
					{
						Player?.ChatNotice( "Free attachment mounting is disabled on this server.", ZNotifyTone.Warn );
						return false;
					}
					string defOpt = DefaultOpticFor( def.Id );
					if ( !IsAttachmentCompatible( def.Id, defOpt, out _ ) )
					{
						Player?.ChatNotice( "No optic rail on this weapon.", ZNotifyTone.Warn );
						return false;
					}
					ZWeaponItem.ApplyAttachmentId( item, defOpt );
				}
				else
				{
					string stockIron = ZWeaponItem.GetDefaultStartIronSightFor( def.Id );
					item.OpticId = stockIron ?? "";
					item.HasOptic = def.HasOptic;
				}
				BroadcastAttachFoley();
				break;
			case 2:
				if ( !canMountNew )
				{
					Player?.ChatNotice( "Free attachment mounting is disabled on this server.", ZNotifyTone.Warn );
					return false;
				}
				string lId = DefaultLaserFor( def.Id );
				if ( !IsAttachmentCompatible( def.Id, lId, out _ ) )
				{
					Player?.ChatNotice( "No underbarrel rail on this weapon.", ZNotifyTone.Warn );
					return false;
				}
				ZWeaponItem.ApplyAttachmentId( item, lId );
				BroadcastAttachFoley();
				break;
			case 3:
				if ( !item.HasGrip && string.IsNullOrEmpty( item.GripId ) )
				{
					if ( !canMountNew )
					{
						Player?.ChatNotice( "Free attachment mounting is disabled on this server.", ZNotifyTone.Warn );
						return false;
					}
					string gId = DefaultGripFor( def.Id );
					if ( !IsAttachmentCompatible( def.Id, gId, out _ ) )
					{
						Player?.ChatNotice( "No foregrip rail on this weapon.", ZNotifyTone.Warn );
						return false;
					}
					ZWeaponItem.ApplyAttachmentId( item, gId );
				}
				else
				{
					item.HasGrip = false;
					item.GripId = "";
				}
				BroadcastAttachFoley();
				break;
			default:
				return false;
		}
		PushSync();
		return true;
	}

	public void ResetWithHands()
	{
		if ( !Networking.IsHost ) return;
		Items.Clear();
		Ammo.Clear();
		Items.Add( ZWeaponItem.Create( "weapon_hands_sh" ) );
		ActiveIndex = 0;
		HasFlashlight = true;
		HasSling = false;
		HasBrassKnuckles = false;
		PushSync();
	}

	private void TryEquipGivenIndex( int idx )
	{
		if ( CanSelectIndex( idx ) ) ActiveIndex = idx;
	}

	public ZWeaponItem Give( string weaponId, int extraMags = 0, bool equip = false, ZWeaponItem customItem = null )
	{
		if ( !Networking.IsHost ) return null;
		var def = ZWeaponDatabase.Get( weaponId );
		if ( def is null ) return null;
		EnsureHandsAtZero();

		// Claws-only classes cannot pick up or carry weapons in round-based modes (sh_headcrabzombie.lua:233, sh_furry.lua:104)
		if ( Player?.PlayerClass is ZPlayerClassId.HeadcrabZombie or ZPlayerClassId.Furry
			&& !(ZConVars.AdminToolsEnabled && ZGameManager.Current?.ModeId == ZGameModeId.Sandbox)
			&& def.Id is not ("weapon_hands_sh" or "weapon_hg_coolhands") )
		{
			return null;
		}

		if ( def.Id == "weapon_hands_sh" )
		{
			if ( equip ) ActiveIndex = 0;
			PushSync();
			return Items[0];
		}

		// Stack grenades up to 3 per stack (preserving multi-grenade customItem stacks)
		if ( def.Category == ZWeaponCategory.Grenade )
		{
			int addCount = Math.Max( 1, customItem?.StackCount ?? 1 );
			var existing = Items.FirstOrDefault( i => i.WeaponId == def.Id && i.StackCount < 3 );
			if ( existing is not null )
			{
				int put = Math.Min( 3 - existing.StackCount, addCount );
				existing.StackCount += put;
				addCount -= put;
				if ( addCount <= 0 )
				{
					if ( equip )
					{
						int exIdx = Items.IndexOf( existing );
						if ( exIdx >= 0 ) TryEquipGivenIndex( exIdx );
					}
					PushSync();
					return existing;
				}
				if ( customItem is not null ) customItem.StackCount = addCount;
			}
		}

		// Duplicate firearm -> strip ammo into reserve (and focus existing weapon if equip=true)
		if ( def.IsFirearm )
		{
			int existingIdx = Items.FindIndex( i => i.WeaponId == def.Id );
			if ( existingIdx >= 0 )
			{
				int rounds = (customItem is not null ? customItem.Clip + (customItem.Chambered ? 1 : 0) : def.ClipSize)
					+ Math.Max( 0, extraMags ) * def.ClipSize;
				if ( rounds > 0 && !string.IsNullOrEmpty( def.AmmoType ) )
				{
					AddAmmo( def.AmmoType, rounds );
					if ( Player is not null )
						BroadcastInventorySoundRpc( SndAmmoTake, Player.GetEyeTransform().Position, 0.65f, Game.Random.Float( 0.95f, 1.05f ), ZSounds.GunFoley );
				}
				if ( equip ) TryEquipGivenIndex( existingIdx );
				PushSync();
				return Items[existingIdx];
			}
		}

		var item = customItem ?? ZWeaponItem.Create( def.Id, loaded: true );
		if ( item is null ) return null;

		if ( def.IsRevolver )
		{
			bool badLen = item.Drum is null || item.Drum.Length != 6;
			int liveCount = badLen ? 0 : item.Drum.Count( c => c == 1 );
			if ( badLen || (!item.DrumRolled && item.Clip > 0 && liveCount == 0) )
			{
				item.Drum = new int[6];
				int live = Math.Clamp( item.Clip, 0, 6 );
				for ( int i = 0; i < 6; i++ ) item.Drum[i] = i < live ? 1 : 0;
			}
		}

		Items.Add( item );
		if ( def.IsFirearm && extraMags > 0 && !string.IsNullOrEmpty( def.AmmoType ) )
			AddAmmo( def.AmmoType, def.ClipSize * extraMags );

		if ( equip ) TryEquipGivenIndex( Items.Count - 1 );
		PushSync();
		return item;
	}

	public void AddAmmo( string ammoType, int amount )
	{
		if ( !Networking.IsHost || string.IsNullOrEmpty( ammoType ) || amount <= 0 ) return;
		string key = ResolveAmmoKey( ammoType, out var def );
		if ( string.IsNullOrEmpty( key ) ) return;
		int baseMax = Math.Max( def?.MaxCarry ?? 180, 180 );
		int maxCarry = Player?.Armor?.Backpack is not null ? (int)(baseMax * 1.5f) : baseMax;
		int cur = Ammo.GetValueOrDefault( key, 0 );
		Ammo[key] = Math.Min( cur + amount, maxCarry );
		SyncedAmmoJson = Json.Serialize( Ammo );
		_lastPushedAmmoHash = ComputeAmmoHash( Ammo );
		Revision++;
		_lastParsedRevision = Revision;
	}

	public int TakeAmmo( string ammoType, int max )
	{
		if ( !Networking.IsHost || max <= 0 || string.IsNullOrEmpty( ammoType ) ) return 0;
		string key = ResolveAmmoKey( ammoType, out _ );
		if ( string.IsNullOrEmpty( key ) ) return 0;
		int cur = Ammo.GetValueOrDefault( key, 0 );
		int take = Math.Min( cur, max );
		if ( take > 0 )
		{
			Ammo[key] = cur - take;
			if ( Ammo[key] <= 0 ) Ammo.Remove( key );
			SyncedAmmoJson = Json.Serialize( Ammo );
			_lastPushedAmmoHash = ComputeAmmoHash( Ammo );
			Revision++;
			_lastParsedRevision = Revision;
		}
		return take;
	}

	public void SelectIndex( int index )
	{
		if ( !Networking.IsHost ) return;
		EnsureHandsAtZero();
		if ( index < 0 || index >= Items.Count ) return;
		if ( Player?.Organism is { LArmAmputated: true, RArmAmputated: true } ) index = 0;
		if ( !CanSelectIndex( index ) ) return;

		var targetItem = Items[index];

		// Sling enforcement: dropping heavy primary on holster if no sling and convar on (disabled in admin Sandbox!)
		bool enforceSlings = ZConVars.EnforceSlings && !(ZConVars.AdminToolsEnabled && ZGameManager.Current?.ModeId == ZGameModeId.Sandbox);
		if ( enforceSlings && !HasSling && ActiveIndex != index && ActiveIndex > 0 && ActiveIndex < Items.Count )
		{
			var curItem = Items[ActiveIndex];
			var cur = ZWeaponDatabase.Get( curItem?.WeaponId );
			if ( cur is not null && cur.Slot == 1 && cur.TwoHanded && cur.IsFirearm )
			{
				Items.RemoveAt( ActiveIndex );
				SpawnDroppedWeapon( curItem, gentle: false );
				index = Items.IndexOf( targetItem );
				if ( index < 0 ) index = 0;
			}
		}

		ActiveIndex = Math.Clamp( index, 0, Items.Count - 1 );
		PushSync();
	}

	/// <summary>Always equips bare hands (weapon_hands_sh at index 0), never cycling into slot-0 melee weapons.</summary>
	public void SelectHands()
	{
		if ( !Networking.IsHost ) return;
		EnsureHandsAtZero();
		SelectIndex( 0 );
	}

	public void SelectSlot( int slot )
	{
		if ( !Networking.IsHost ) return;
		EnsureHandsAtZero();
		if ( slot < 0 ) return;
		if ( slot == 0 && Player?.Organism is { LArmAmputated: true, RArmAmputated: true } )
		{
			SelectIndex( 0 );
			return;
		}
		var matches = GetSelectableIndicesInSlot( slot );
		if ( matches.Count == 0 )
		{
			// Keys 7-9 (slots 6-8): direct inventory index fallback when bound
			if ( slot >= 6 && slot < Items.Count && CanSelectIndex( slot ) )
				SelectIndex( slot );
			return;
		}
		int curPos = matches.IndexOf( ActiveIndex );
		SelectIndex( matches[(curPos + 1) % matches.Count] );
	}

	public void CycleSlot( int dir )
	{
		if ( !Networking.IsHost ) return;
		EnsureHandsAtZero();
		if ( dir == 0 ) return;
		var ordered = GetOrderedSelectableIndices();
		if ( ordered.Count <= 1 ) return;
		int step = dir > 0 ? 1 : -1;
		int pos = ordered.IndexOf( ActiveIndex );
		int nextPos = pos < 0
			? (step > 0 ? 0 : ordered.Count - 1)
			: ((pos + step) % ordered.Count + ordered.Count) % ordered.Count;
		SelectIndex( ordered[nextPos] );
	}

	public void RemoveItem( ZWeaponItem item )
	{
		if ( !Networking.IsHost || item is null || item.WeaponId == "weapon_hands_sh" ) return;
		int idx = Items.IndexOf( item );
		if ( idx < 0 ) return;
		Items.RemoveAt( idx );
		if ( idx < ActiveIndex ) ActiveIndex--;
		else if ( idx == ActiveIndex || ActiveIndex >= Items.Count ) ActiveIndex = 0;
		PushSync();
	}

	public void DropActive( bool gentle = false ) => DropIndex( ActiveIndex, gentle );

	private void SpawnDroppedWeapon( ZWeaponItem item, bool gentle )
	{
		if ( item is null || Player is null ) return;
		var eye = Player.GetEyeTransform();
		var spawnPos = eye.Position + eye.Forward * 22f;
		if ( Scene.IsValid() )
		{
			var tr = Scene.Trace.Ray( eye.Position, spawnPos )
				.IgnoreGameObjectHierarchy( Player.GameObject )
				.WithoutTags( "player", "ragdoll", "pickup", "effect", "trigger", "weapon", "localweapon" )
				.Run();
			if ( tr.Hit )
				spawnPos = tr.HitPosition + tr.Normal * 6f;
		}
		var vel = gentle ? Vector3.Random * 30f : eye.Forward * 240f + Player.GetVelocity();
		ZWorldPickup.SpawnWeapon( Scene, item, spawnPos, vel );
	}

	public void DropIndex( int index, bool gentle = false )
	{
		if ( !Networking.IsHost ) return;
		EnsureHandsAtZero();
		if ( index < 0 || index >= Items.Count ) return;
		var item = Items[index];
		if ( item is null || item.WeaponId == "weapon_hands_sh" ) return;

		// Dropping an armed/cooking grenade drops a live ZThrownGrenade instead of an inert pickup (weapon_hg_grenade_tpik.lua:206-219)
		var def = ZWeaponDatabase.Get( item.WeaponId );
		if ( index == ActiveIndex && def is { Category: ZWeaponCategory.Grenade }
			&& Player?.Weapons is { } wep && (wep.GrenadeReady || wep.IsCookingGrenade) )
		{
			int prevStack = item.StackCount;
			ActiveIndex = 0;
			PushSync();
			// Fallback if OnActiveWeaponChanged did not consume the armed grenade item
			if ( Items.Contains( item ) && item.StackCount == prevStack && Player is not null )
			{
				var eye = Player.GetEyeTransform();
				var vel = Player.GetVelocity();
				if ( Player.Controller?.IsOnGround == true ) vel *= 0.5f;
				ZThrownGrenade.Spawn( Scene, def.Id, eye.Position + eye.Forward * 18f, vel, 3.5f, Player.GameObject );
				item.StackCount--;
				if ( item.StackCount <= 0 ) RemoveItem( item );
				else PushSync();
			}
			return;
		}

		Items.RemoveAt( index );
		if ( index < ActiveIndex ) ActiveIndex--;
		else if ( ActiveIndex == index || ActiveIndex >= Items.Count ) ActiveIndex = 0;
		PushSync();

		if ( !gentle && Player?.Organism is { Alive: true, Otrub: false } )
		{
			Player.BroadcastGestureAnimRpc( "gesture_item_drop" );
			Player.AddCameraPunchRpc( new Angles( 1f, -2f, 1f ) );
		}

		SpawnDroppedWeapon( item, gentle );
	}

	public void UnloadActive() => UnloadIndex( ActiveIndex );

	public void UnloadIndex( int index )
	{
		if ( !Networking.IsHost || index < 0 || index >= Items.Count ) return;
		if ( index == ActiveIndex && (Player?.Weapons is { IsReloading: true } || (Player?.Weapons?.ShootgunReloadUntil ?? 0f) > Time.Now) )
			return;
		var item = Items[index];
		var def = ZWeaponDatabase.Get( item?.WeaponId );
		if ( item is null || def is null || !def.IsFirearm ) return;
		int total = item.Clip + (item.Chambered ? 1 : 0);
		if ( total <= 0 ) { Player?.ChatNotice( "Already empty.", ZNotifyTone.Neutral ); return; }
		item.Clip = 0;
		item.Chambered = false;
		if ( item.Drum is not null )
		{
			item.Drum = new[] { 0, 0, 0, 0, 0, 0 };
			item.DrumRolled = false;
		}
		if ( !string.IsNullOrEmpty( def.AmmoType ) ) AddAmmo( def.AmmoType, total );
		if ( Player is not null )
			BroadcastInventorySoundRpc( SndAmmoTake, Player.GetEyeTransform().Position, 0.65f, Game.Random.Float( 0.95f, 1.05f ), ZSounds.PistolMagOut );
		Player?.ChatNotice( $"Unloaded {total} rounds.", ZNotifyTone.Neutral );
		PushSync();
	}

	public void EnforceFakeHolster()
	{
		if ( !Networking.IsHost ) return;
		EnsureHandsAtZero();
		var d = ActiveDef;
		if ( d is not null && d.Id != "weapon_hands_sh" && !d.WorkWithFake )
		{
			ActiveIndex = 0;
			PushSync();
		}
	}

	public void ExportToLoot( List<ZLootItem> loot )
	{
		if ( !Networking.IsHost || loot is null ) return;
		foreach ( var item in Items )
		{
			if ( item is null || item.WeaponId == "weapon_hands_sh" ) continue;
			var def = ZWeaponDatabase.Get( item.WeaponId );
			loot.Add( new ZLootItem
			{
				Kind = "weapon",
				Id = item.WeaponId,
				DisplayName = def?.Name ?? item.WeaponId,
				Amount = item.StackCount,
				Clip = item.Clip,
				Chambered = item.Chambered,
				MedPool = item.MedPool,
				BloodBagType = item.BloodBagType,
				ItemJson = Json.Serialize( item )
			} );
		}
		foreach ( var kv in Ammo )
		{
			if ( kv.Value <= 0 ) continue;
			loot.Add( new ZLootItem
			{
				Kind = "ammo",
				Id = kv.Key,
				DisplayName = $"{kv.Key} x{kv.Value}",
				Amount = kv.Value
			} );
		}
		ResetWithHands();
	}
}
