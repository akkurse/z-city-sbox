namespace ZCity;

/// <summary>
/// Runtime instance of a carried weapon, medicine, grenade, or tool (serializable to JSON for UI/network sync).
/// </summary>
public sealed class ZWeaponItem
{
	public string WeaponId { get; set; }
	public int Clip { get; set; }
	public bool Chambered { get; set; }
	public ZFireMode FireMode { get; set; } = ZFireMode.Semi;
	public bool Suppressed { get; set; }
	public bool HasLaser { get; set; }
	public int LaserToggle { get; set; } // 0=off, 1=laser, 2=flashlight, 3=both (sh_attachment.lua:375-420)
	public bool LaserOn
	{
		get => (LaserToggle & 1) != 0;
		set => LaserToggle = value ? (LaserToggle | 1) : (LaserToggle & ~1);
	}
	public bool HasOptic { get; set; }
	public bool HasGrip { get; set; }
	public string OpticId { get; set; } = "";
	public string BarrelId { get; set; } = "";
	public string GripId { get; set; } = "";
	public string LaserId { get; set; } = "";
	public string MagwellId { get; set; } = "";

	// Medicine / consumable pools
	public float MedPool { get; set; }
	public float MedSub1 { get; set; }
	public float MedSub2 { get; set; }
	public float MedSub3 { get; set; }
	public float MedSub4 { get; set; }
	public int MedMode { get; set; }
	public ZBloodType BloodBagType { get; set; } = ZBloodType.ONeg;

	// Grenades / stackables
	public int StackCount { get; set; } = 1;

	// Revolver 6-chamber Russian roulette drum (1=live, 0=empty, -1=spent)
	public int[] Drum { get; set; }
	public bool DrumRolled { get; set; }

	// Poisoning / Traitor state
	public bool CurarePoisoned { get; set; }
	public float KcnPotency { get; set; }
	public bool IedPlanted { get; set; }
	public Guid PlantedEntityId { get; set; }
	public int ModeFlag { get; set; } // stab/slash, claw/blunt, spray/bash, etc.

	public static ZWeaponItem Create( string weaponId, bool loaded = true )
	{
		var def = ZWeaponDatabase.Get( weaponId );
		if ( def is null ) return null;
		bool isOpenBolt = (ZWeaponExactData.TryGet( def.Id, out var wEx ) && wEx.OpenBolt) || def.OpenBolt;
		bool chamber = loaded && def.IsFirearm && def.SupportsChamber && !isOpenBolt && def.ClipSize > 0;
		var item = new ZWeaponItem
		{
			WeaponId = def.Id,
			Clip = loaded && def.IsFirearm ? (chamber ? def.ClipSize - 1 : def.ClipSize) : 0,
			Chambered = chamber,
			FireMode = def.IsBurstOnly ? ZFireMode.Burst : (def.SupportsAuto ? ZFireMode.Auto : ZFireMode.Semi),
			Suppressed = def.Suppressed,
			HasOptic = def.HasOptic,
			StackCount = 1
		};
		if ( def.IsRevolver )
		{
			item.Drum = new int[6];
			int live = Math.Clamp( item.Clip, 0, 6 );
			for ( int i = 0; i < 6; i++ ) item.Drum[i] = i < live ? 1 : 0;
		}
		switch ( def.Id )
		{
			case "weapon_bandage_sh": item.MedPool = 40f; break;
			case "weapon_bigbandage_sh": item.MedPool = 150f; break;
			case "weapon_medkit_sh": item.MedPool = 80f; item.MedSub1 = 1f; item.MedSub2 = 10f; item.MedSub3 = 1f; item.MedSub4 = 1f; break;
			case "weapon_bloodbag": item.MedPool = 1f; item.BloodBagType = ZBloodType.ONeg; break;
			case "weapon_tourniquet":
			case "weapon_morphine":
			case "weapon_fentanyl":
			case "weapon_adrenaline":
			case "weapon_painkillers":
			case "weapon_painkillers_tpik":
			case "weapon_naloxone":
			case "weapon_mannitol":
			case "weapon_betablock":
			case "weapon_needle":
			case "weapon_thiamine":
			case "weapon_fury13":
			case "weapon_fury16":
				item.MedPool = 1f; break;
			case "weapon_bigconsumable":
			case "weapon_smallconsumable":
				item.MedPool = 6f; break;
			case "weapon_bigconsumable_tpik":
			case "weapon_smallconsumable_tpik":
				item.MedPool = 1f; break;
			case "weapon_hg_mug":
				item.MedPool = 4f; break;
			case "weapon_pluviska":
				item.MedPool = 51f; break;
			case "weapon_ducttape":
			case "weapon_hg_extinguisher":
				item.MedPool = 100f; break;
			case "weapon_matches":
			case "weapon_traitor_poison_consumable":
				item.MedPool = 5f; break;
			case "weapon_hammer":
				item.MedPool = 3f; item.MedMode = 1; break;
			case "weapon_taser":
				item.Clip = loaded ? 1 : 0;
				if ( !def.IsFirearm ) item.MedPool = 3f;
				break;
			case "weapon_tranquilizer":
				if ( loaded && item.Clip <= 0 ) item.Clip = 5;
				break;
		}
		ApplyStartAttachments( item, def );
		return item;
	}

	internal static bool TryResolveAttachmentMeta( string attId, out string slot, out bool isScope )
	{
		slot = null;
		isScope = false;
		if ( string.IsNullOrEmpty( attId ) ) return false;

		var cat = ZGModCatalog.GetAttachment( attId );
		if ( cat is not null )
		{
			slot = cat.Slot;
			isScope = cat.IsScope;
			return !string.IsNullOrEmpty( slot );
		}
		if ( ZAttachmentExactData.TryGet( attId, out var ex ) && !string.IsNullOrEmpty( ex.Model ) && !string.IsNullOrEmpty( ex.Slot ) )
		{
			slot = ex.Slot;
			isScope = ex.IsOptic;
			return true;
		}
		return false;
	}

	internal static bool ApplyAttachmentId( ZWeaponItem item, string attId )
	{
		if ( item is null || !TryResolveAttachmentMeta( attId, out string slot, out bool isScope ) ) return false;
		switch ( slot.ToLowerInvariant() )
		{
			case "sight":
				item.OpticId = attId;
				item.HasOptic = isScope;
				return true;
			case "barrel":
				item.BarrelId = attId;
				item.Suppressed = true;
				return true;
			case "grip":
				item.GripId = attId;
				item.HasGrip = true;
				return true;
			case "underbarrel":
				item.LaserId = attId;
				item.HasLaser = true;
				item.LaserToggle = (item.LaserToggle & 2) | 1;
				return true;
			case "magwell":
			case "agsmag":
				item.MagwellId = attId;
				return true;
			default:
				return false;
		}
	}

	internal static string GetDefaultStartIronSightFor( string weaponId )
	{
		if ( string.IsNullOrEmpty( weaponId ) ) return null;
		bool substitutedTo416 = false;
		if ( ZWeaponExactData.TryGet( weaponId, out var wEx ) )
		{
			substitutedTo416 = !string.IsNullOrEmpty( wEx.WorldModelFake )
				&& wEx.WorldModelFake.EndsWith( "c_ud_m16.mdl", StringComparison.OrdinalIgnoreCase )
				&& !weaponId.Contains( "sr25", StringComparison.OrdinalIgnoreCase )
				&& string.IsNullOrEmpty( ZGModContent.ResolvePath( "mount://gmod/" + wEx.WorldModelFake + ".vmdl" ) );

			if ( wEx.StartAtt is { Length: > 0 } )
			{
				foreach ( var rawId in wEx.StartAtt )
				{
					if ( string.IsNullOrWhiteSpace( rawId ) ) continue;
					string id = rawId.Trim();
					if ( substitutedTo416 && id is "ironsight2" or "ironsight3" ) id = "ironsight1";
					if ( id.StartsWith( "ironsight", StringComparison.OrdinalIgnoreCase ) && TryResolveAttachmentMeta( id, out string slot, out _ ) && slot == "sight" )
						return id;
				}
			}
		}
		if ( substitutedTo416 || weaponId.Equals( "weapon_hk416", StringComparison.OrdinalIgnoreCase ) )
			return "ironsight1";
		return null;
	}

	private static void ApplyStartAttachments( ZWeaponItem item, ZWeaponDef def )
	{
		if ( item is null || def is null ) return;

		bool substitutedTo416 = false;
		if ( ZWeaponExactData.TryGet( def.Id, out var wEx ) )
		{
			substitutedTo416 = !string.IsNullOrEmpty( wEx.WorldModelFake )
				&& wEx.WorldModelFake.EndsWith( "c_ud_m16.mdl", StringComparison.OrdinalIgnoreCase )
				&& !def.Id.Contains( "sr25", StringComparison.OrdinalIgnoreCase )
				&& string.IsNullOrEmpty( ZGModContent.ResolvePath( "mount://gmod/" + wEx.WorldModelFake + ".vmdl" ) );

			if ( wEx.StartAtt is { Length: > 0 } )
			{
				foreach ( var rawId in wEx.StartAtt )
				{
					if ( string.IsNullOrWhiteSpace( rawId ) ) continue;
					string attId = rawId.Trim();
					if ( attId.Equals( "agsmag", StringComparison.OrdinalIgnoreCase ) )
						attId = "agsmag0";
					if ( substitutedTo416 && attId is "ironsight2" or "ironsight3" )
						attId = "ironsight1";
					ApplyAttachmentId( item, attId );
				}
			}
		}

		// Integrated underbarrel lasers per weapon_taser.lua:98 & weapon_hg_rebelrpg.lua:88
		if ( def.Id.Equals( "weapon_taser", StringComparison.OrdinalIgnoreCase ) && string.IsNullOrEmpty( item.LaserId ) )
			ApplyAttachmentId( item, "lasertaser0" );
		else if ( def.Id.Equals( "weapon_hg_rebelrpg", StringComparison.OrdinalIgnoreCase ) && string.IsNullOrEmpty( item.LaserId ) )
			ApplyAttachmentId( item, "laserrpg0" );

		// Fallback iron sight ONLY if c_ud_m16 was genuinely absent and fell back to v_416c, or on weapon_hk416.
		if ( (substitutedTo416 || def.Id.Equals( "weapon_hk416", StringComparison.OrdinalIgnoreCase ))
			&& string.IsNullOrEmpty( item.OpticId ) )
		{
			string fallbackSight = GetDefaultStartIronSightFor( "weapon_hk416" ) ?? "ironsight1";
			ApplyAttachmentId( item, fallbackSight );
		}
	}

	public bool IsDepletedMedicine()
	{
		var def = ZWeaponDatabase.Get( WeaponId );
		if ( def is null ) return true;
		if ( def.Id is "weapon_bloodbag" or "weapon_morphine" or "weapon_fentanyl" ) return false;
		if ( def.Id == "weapon_medkit_sh" ) return MedPool <= 0.1f && MedSub1 <= 0f && MedSub2 <= 0f && MedSub3 <= 0f && MedSub4 <= 0f;
		if ( def.Category is ZWeaponCategory.Medicine or ZWeaponCategory.Consumable ) return MedPool <= 0.1f;
		return false;
	}
}

/// <summary>
/// Manages player's carried weapons, reserve ammo, sling/flashlight virtual items, and looting.
/// Host-authoritative with compact JSON snapshot synced to owner.
/// </summary>
public sealed partial class ZInventory : Component
{
	[Sync( SyncFlags.FromHost )] public string SyncedItemsJson { get; set; } = "[]";
	[Sync( SyncFlags.FromHost )] public string SyncedAmmoJson { get; set; } = "{}";
	[Sync( SyncFlags.FromHost )] public int ActiveIndex { get; set; }
	[Sync( SyncFlags.FromHost )] public string ActiveWeaponId { get; set; } = "weapon_hands_sh";
	[Sync( SyncFlags.FromHost )] public bool HasFlashlight { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool HasSling { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HasBrassKnuckles { get; set; }
	[Sync( SyncFlags.FromHost )] public bool ActiveSuppressed { get; set; }
	[Sync( SyncFlags.FromHost )] public string ActiveOpticId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string ActiveBarrelId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string ActiveGripId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string ActiveLaserId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public string ActiveMagwellId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public int ActiveLaserToggle { get; set; }
	[Sync( SyncFlags.FromHost )] public bool ActiveLaserOn { get; set; }
	[Sync( SyncFlags.FromHost )] public int Revision { get; set; }
	// Hot per-shot/per-use active item state: tiny compact sync fields so firing a bullet never re-serializes the full inventory JSON.
	[Sync( SyncFlags.FromHost )] public int SyncedActiveClip { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SyncedActiveChambered { get; set; }
	[Sync( SyncFlags.FromHost )] public float SyncedActiveMedPool { get; set; }
	[Sync( SyncFlags.FromHost )] public int SyncedActiveDrumLen { get; set; }
	[Sync( SyncFlags.FromHost )] public int SyncedActiveDrumCode { get; set; }

	public List<ZWeaponItem> Items { get; private set; } = new();
	public Dictionary<string, int> Ammo { get; private set; } = new( StringComparer.OrdinalIgnoreCase );

	private int _lastParsedRevision = -1;
	private string _lastParsedItemsJson = "";
	private string _lastParsedAmmoJson = "";
	private string _lastNotifiedWeaponId = "";
	private ZWeaponItem _lastNotifiedItem;
	private ZPlayer _cachedPlayer;
	public ZPlayer Player => _cachedPlayer.IsValid() ? _cachedPlayer : (_cachedPlayer = GetComponent<ZPlayer>());

	public int ActiveClipSize => GetEffectiveClipSize( ActiveItem, ActiveDef );

	public static int GetEffectiveClipSize( ZWeaponItem item, ZWeaponDef def )
	{
		if ( !string.IsNullOrEmpty( item?.MagwellId ) && ZAttachmentExactData.TryGet( item.MagwellId, out var mEx ) && mEx.Capacity > 0 )
			return mEx.Capacity;
		return def?.ClipSize ?? 0;
	}

	[Rpc.Broadcast]
	private void BroadcastInventorySoundRpc( string canonicalPath, Vector3 pos, float vol, float pitch, string fallbackEvent )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !string.IsNullOrEmpty( canonicalPath ) && ZGModContent.TryPlayMountedSound( canonicalPath, pos, vol, pitch, 1400f ) )
			return;
		if ( !string.IsNullOrEmpty( fallbackEvent ) )
			ZMath.PlaySound3D( fallbackEvent, pos, vol, pitch );
	}

	public ZWeaponItem ActiveItem
	{
		get
		{
			EnsureClientSynced();
			if ( !Networking.IsHost && !string.IsNullOrEmpty( ActiveWeaponId ) )
			{
				if ( ActiveIndex >= 0 && ActiveIndex < Items.Count
					&& string.Equals( Items[ActiveIndex]?.WeaponId, ActiveWeaponId, StringComparison.OrdinalIgnoreCase ) )
					return Items[ActiveIndex];
				for ( int i = 0; i < Items.Count; i++ )
				{
					if ( string.Equals( Items[i]?.WeaponId, ActiveWeaponId, StringComparison.OrdinalIgnoreCase ) )
						return Items[i];
				}
				return null;
			}
			if ( ActiveIndex >= 0 && ActiveIndex < Items.Count ) return Items[ActiveIndex];
			return Items.Count > 0 ? Items[0] : null;
		}
	}

	public ZWeaponDef ActiveDef
	{
		get
		{
			EnsureClientSynced();
			if ( !Networking.IsHost && !string.IsNullOrEmpty( ActiveWeaponId ) )
				return ZWeaponDatabase.Get( ActiveWeaponId );
			return ZWeaponDatabase.Get( ActiveItem?.WeaponId ?? ActiveWeaponId );
		}
	}

	public void EnsureClientSynced()
	{
		if ( Networking.IsHost ) return;
		string itemsJson = SyncedItemsJson ?? "[]";
		string ammoJson = SyncedAmmoJson ?? "{}";
		if ( !string.Equals( _lastParsedItemsJson, itemsJson, StringComparison.Ordinal )
			|| !string.Equals( _lastParsedAmmoJson, ammoJson, StringComparison.Ordinal ) )
		{
			_lastParsedItemsJson = itemsJson;
			_lastParsedAmmoJson = ammoJson;
			try
			{
				Items = Json.Deserialize<List<ZWeaponItem>>( itemsJson ) ?? new();
				var parsedAmmo = Json.Deserialize<Dictionary<string, int>>( ammoJson );
				Ammo = parsedAmmo is not null
					? new Dictionary<string, int>( parsedAmmo, StringComparer.OrdinalIgnoreCase )
					: new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
			}
			catch
			{
				Items ??= new();
				Ammo ??= new( StringComparer.OrdinalIgnoreCase );
			}
		}
		_lastParsedRevision = Revision;
		ApplyActiveHotState();
	}

	// Applies compact active-item hot fields (clip / chamber / drum / med pool) onto the parsed active item.
	private void ApplyActiveHotState()
	{
		var items = Items;
		if ( items is null || items.Count == 0 ) return;
		ZWeaponItem it = null;
		if ( ActiveIndex >= 0 && ActiveIndex < items.Count )
		{
			var candidate = items[ActiveIndex];
			if ( string.IsNullOrEmpty( ActiveWeaponId ) || string.Equals( candidate?.WeaponId, ActiveWeaponId, StringComparison.OrdinalIgnoreCase ) )
				it = candidate;
		}
		if ( it is null && !string.IsNullOrEmpty( ActiveWeaponId ) )
		{
			for ( int i = 0; i < items.Count; i++ )
			{
				if ( string.Equals( items[i]?.WeaponId, ActiveWeaponId, StringComparison.OrdinalIgnoreCase ) )
				{
					it = items[i];
					break;
				}
			}
		}
		if ( it is null ) return;

		if ( it.Clip != SyncedActiveClip ) it.Clip = SyncedActiveClip;
		if ( it.Chambered != SyncedActiveChambered ) it.Chambered = SyncedActiveChambered;
		if ( it.MedPool != SyncedActiveMedPool ) it.MedPool = SyncedActiveMedPool;
		if ( SyncedActiveDrumLen > 0 )
		{
			int len = Math.Min( SyncedActiveDrumLen, 12 );
			if ( it.Drum is null || it.Drum.Length != len ) it.Drum = new int[len];
			for ( int i = 0; i < len; i++ )
			{
				int v = (SyncedActiveDrumCode >> (i * 2)) & 3;
				it.Drum[i] = v == 2 ? -1 : v;
			}
		}
	}

	private static ZWeaponExact ResolveAttachmentRig( string weaponId )
	{
		if ( string.IsNullOrEmpty( weaponId ) ) return null;
		return ZWeaponExactData.TryGet( weaponId, out var wEx ) ? wEx : null;
	}

	public static bool IsAttachmentCompatible( string weaponId, string attId, out string resolvedSlot )
	{
		resolvedSlot = null;
		if ( string.IsNullOrEmpty( weaponId ) || string.IsNullOrEmpty( attId ) ) return false;
		if ( !ZWeaponItem.TryResolveAttachmentMeta( attId, out resolvedSlot, out _ ) ) return false;

		var rig = ResolveAttachmentRig( weaponId );
		var own = ZWeaponExactData.TryGet( weaponId, out var raw ) ? raw : null;
		var avail = rig?.AvailableAttachments ?? own?.AvailableAttachments;
		if ( avail is null || avail.Count == 0 ) return false;

		string slotKey = resolvedSlot.ToLowerInvariant();
		if ( !avail.TryGetValue( slotKey, out var spec ) || spec is null ) return false;

		if ( spec.ExplicitList is not null )
		{
			foreach ( var it in spec.ExplicitList )
				if ( it.Id.Equals( attId, StringComparison.OrdinalIgnoreCase ) ) return true;
		}
		if ( spec.ExplicitByKey is not null )
		{
			foreach ( var kv in spec.ExplicitByKey )
				if ( kv.Key.Equals( attId, StringComparison.OrdinalIgnoreCase ) || kv.Value.Id.Equals( attId, StringComparison.OrdinalIgnoreCase ) )
					return true;
		}

		string mountType = null;
		if ( ZAttachmentExactData.TryGet( attId, out var aEx ) && !string.IsNullOrEmpty( aEx.MountType ) )
			mountType = aEx.MountType;
		else if ( ZGModCatalog.GetAttachment( attId ) is { } cat && !string.IsNullOrEmpty( cat.MountType ) )
			mountType = cat.MountType;

		if ( !string.IsNullOrEmpty( mountType ) )
		{
			if ( spec.MountTypes is not null )
			{
				foreach ( var mt in spec.MountTypes )
					if ( string.Equals( mt, mountType, StringComparison.OrdinalIgnoreCase ) ) return true;
			}
			if ( spec.MountByType is not null && spec.MountByType.ContainsKey( mountType ) )
				return true;
		}
		return false;
	}

	private static bool IsCannotRemoveAttachment( string weaponId, string slot, string currentId )
	{
		if ( string.Equals( weaponId, "weapon_tranquilizer", StringComparison.OrdinalIgnoreCase ) && slot is "barrel" or "suppressor" )
			return true;
		if ( slot is "agsmag" && string.Equals( currentId, "agsmag0", StringComparison.OrdinalIgnoreCase ) )
			return true;
		if ( slot is "underbarrel" or "laser" && (string.Equals( currentId, "lasertaser0", StringComparison.OrdinalIgnoreCase ) || string.Equals( currentId, "laserrpg0", StringComparison.OrdinalIgnoreCase )) )
			return true;
		return false;
	}

	public static string DefaultBarrelFor( string weaponId )
	{
		var rig = ResolveAttachmentRig( weaponId );
		if ( rig?.AvailableAttachments is not null && rig.AvailableAttachments.TryGetValue( "barrel", out var bSpec ) && bSpec?.ExplicitList is { Length: > 0 } )
		{
			foreach ( var ex in bSpec.ExplicitList )
			{
				if ( !string.IsNullOrEmpty( ex.Id ) && !ex.Id.Equals( "supressor6", StringComparison.OrdinalIgnoreCase ) )
					return ex.Id;
			}
			return bSpec.ExplicitList[0].Id;
		}
		var a = ZGModContent.GetWeaponAsset( weaponId );
		if ( !string.IsNullOrEmpty( a?.BarrelType ) && ZGModCatalog.Attachments.ContainsKey( a.BarrelType ) ) return a.BarrelType;
		var d = ZWeaponDatabase.Get( weaponId );
		if ( d is null ) return "supressor2";
		if ( d.Category == ZWeaponCategory.Shotgun ) return "supressor5";
		if ( d.Category is ZWeaponCategory.Pistol or ZWeaponCategory.Revolver or ZWeaponCategory.SMG ) return "supressor4";
		if ( weaponId.Contains( "ak", StringComparison.OrdinalIgnoreCase ) || weaponId.Contains( "vpo", StringComparison.OrdinalIgnoreCase ) || weaponId.Contains( "rpk", StringComparison.OrdinalIgnoreCase ) ) return "supressor1";
		if ( d.Category == ZWeaponCategory.Sniper || (d.AmmoType?.StartsWith( "7.62x5", StringComparison.OrdinalIgnoreCase ) ?? false) ) return "supressor7";
		return "supressor2";
	}

	private static bool HasMountType( string[] mounts, string target )
	{
		for ( int i = 0; i < mounts.Length; i++ )
			if ( string.Equals( mounts[i], target, StringComparison.OrdinalIgnoreCase ) )
				return true;
		return false;
	}

	public static string DefaultOpticFor( string weaponId )
	{
		var d = ZWeaponDatabase.Get( weaponId );
		var rig = ResolveAttachmentRig( weaponId );
		if ( rig?.AvailableAttachments is not null && rig.AvailableAttachments.TryGetValue( "sight", out var sSpec ) && sSpec?.MountTypes is { Length: > 0 } )
		{
			if ( HasMountType( sSpec.MountTypes, "picatinny" ) )
				return d?.Category == ZWeaponCategory.Sniper ? "optic3" : "holo14";
			if ( HasMountType( sSpec.MountTypes, "dovetail" ) )
				return "optic4";
			if ( HasMountType( sSpec.MountTypes, "pistolmount" ) )
				return "holo16";
			if ( HasMountType( sSpec.MountTypes, "kar98mount" ) )
				return "optic12";
			if ( HasMountType( sSpec.MountTypes, "agsmount" ) )
				return "optic13";
		}
		var ga = ZGModContent.GetWeaponAsset( weaponId );
		return ga?.MountType switch
		{
			"dovetail" => "optic4",
			"pistolmount" => "holo16",
			"kar98mount" => "optic12",
			_ => d?.Category == ZWeaponCategory.Sniper ? "optic3" : "holo14"
		};
	}

	public static string DefaultGripFor( string weaponId )
	{
		var rig = ResolveAttachmentRig( weaponId );
		if ( rig?.AvailableAttachments is not null && rig.AvailableAttachments.TryGetValue( "grip", out var gSpec ) && gSpec?.MountTypes is { Length: > 0 } )
		{
			if ( HasMountType( gSpec.MountTypes, "picatinny" ) ) return "grip1";
			if ( HasMountType( gSpec.MountTypes, "ak74" ) ) return "grip_akdong";
		}
		return "grip1";
	}

	public static string DefaultLaserFor( string weaponId )
	{
		var rig = ResolveAttachmentRig( weaponId );
		if ( rig?.AvailableAttachments is not null && rig.AvailableAttachments.TryGetValue( "underbarrel", out var uSpec ) && uSpec?.MountTypes is { Length: > 0 } )
		{
			if ( HasMountType( uSpec.MountTypes, "picatinny_small" ) ) return "laser2";
			if ( HasMountType( uSpec.MountTypes, "picatinny" ) ) return "laser4";
		}
		return "laser2";
	}

	public bool ActiveWeaponHasFlashlight()
	{
		EnsureClientSynced();
		if ( string.IsNullOrEmpty( ActiveLaserId ) ) return false;
		if ( ZAttachmentExactData.TryGet( ActiveLaserId, out var lEx ) && lEx.SupportFlashlight ) return true;
		if ( ZGModCatalog.GetAttachment( ActiveLaserId ) is { HasFlashlight: true } ) return true;
		return false;
	}

	public bool CanUseHandheldFlashlight()
	{
		EnsureClientSynced();
		if ( !HasFlashlight ) return false;
		if ( ActiveWeaponHasFlashlight() ) return false;
		var def = ActiveDef;
		if ( def is { IsFirearm: true, TwoHanded: true } && Player?.PlayerClass != ZPlayerClassId.Gordon )
			return false;
		return true;
	}

	private static string ResolveAmmoKey( string ammoType, out ZAmmoDef def )
	{
		def = null;
		if ( string.IsNullOrEmpty( ammoType ) ) return "";
		if ( ZAmmoDatabase.ByName.TryGetValue( ammoType, out def ) ) return def.Name;
		var compact = ammoType.Replace( " ", "" );
		if ( ZAmmoDatabase.ByName.TryGetValue( compact, out def ) ) return def.Name;
		foreach ( var kv in ZAmmoDatabase.ByName )
		{
			if ( kv.Key.Contains( ammoType, StringComparison.OrdinalIgnoreCase ) )
			{
				def = kv.Value;
				return def.Name;
			}
		}
		// Preserve unrecognized ammo names (e.g. "RPG-7 Projectile") instead of aliasing to 9x19mm Default.
		return ammoType.Trim();
	}

	public bool CanSelectIndex( int index )
	{
		EnsureClientSynced();
		if ( index < 0 || index >= Items.Count ) return false;
		if ( index == 0 ) return true; // Hands slot (0) is always accessible.
		if ( Player?.Organism is { LArmAmputated: true, RArmAmputated: true } ) return false;
		if ( Player?.Organism?.Handcuffed == true )
			return Items[index]?.WeaponId == "weapon_handcuffs_key";
		if ( Player?.Fake?.IsFaked == true )
		{
			var d = ZWeaponDatabase.Get( Items[index]?.WeaponId );
			if ( d is not null && d.Id != "weapon_hands_sh" && !d.WorkWithFake )
				return false;
		}
		return true;
	}

	public List<int> GetSelectableIndicesInSlot( int slot )
	{
		EnsureClientSynced();
		var matches = new List<int>();
		if ( slot < 0 ) return matches;
		for ( int i = 0; i < Items.Count; i++ )
		{
			if ( !CanSelectIndex( i ) ) continue;
			var d = ZWeaponDatabase.Get( Items[i]?.WeaponId );
			if ( d is not null && ZMath.GetDisplaySlot( d ) == slot )
				matches.Add( i );
		}
		return matches;
	}

	public List<int> GetOrderedSelectableIndices()
	{
		EnsureClientSynced();
		var ordered = new List<int>( Items.Count );
		for ( int slot = 0; slot <= 5; slot++ )
		{
			for ( int i = 0; i < Items.Count; i++ )
			{
				if ( !CanSelectIndex( i ) ) continue;
				var d = ZWeaponDatabase.Get( Items[i]?.WeaponId );
				if ( d is not null && ZMath.GetDisplaySlot( d ) == slot )
					ordered.Add( i );
			}
		}
		return ordered;
	}

	public int GetAmmo( string ammoType )
	{
		EnsureClientSynced();
		if ( string.IsNullOrEmpty( ammoType ) ) return 0;
		string key = ResolveAmmoKey( ammoType, out _ );
		return string.IsNullOrEmpty( key ) ? 0 : Ammo.GetValueOrDefault( key, 0 );
	}

	public bool HasWeapon( string weaponId )
	{
		EnsureClientSynced();
		for ( int i = 0; i < Items.Count; i++ )
			if ( Items[i].WeaponId == weaponId ) return true;
		return false;
	}

	public float TotalWeight()
	{
		EnsureClientSynced();
		float w = 0f;
		foreach ( var i in Items )
			w += ZWeaponDatabase.Get( i.WeaponId )?.Weight ?? 1f;
		w = Math.Max( w - 1f, 0f );
		foreach ( var kv in Ammo )
		{
			ResolveAmmoKey( kv.Key, out var ad );
			w += (ad?.Force ?? 15f) * kv.Value / 1500f;
		}
		if ( HasSling ) w += 1f;
		if ( Player?.Armor?.Backpack is not null ) w *= 0.7f; // Backpack relieves 30% of carried item/ammo weight
		return w;
	}

}
