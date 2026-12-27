namespace ZCity;

public sealed partial class ZWorldPickup
{
	private void Server_OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _pickedUp || Time.Now - _spawnedAt < 0.05f ) return;
		float impactSpeed = collision.Contact.Speed.Length;

		// Physical dropped item floor/wall impact clatter (shared.lua:2582, > 80 HU/s, 0.2s cooldown)
		if ( impactSpeed > 80f && Time.Now >= _nextImpactSnd )
		{
			_nextImpactSnd = Time.Now + 0.2f;
			PlayImpactSoundRpc( Kind, collision.Contact.Point, impactSpeed );
		}

		// Iconic Z-City 1/45 negligent drop-fire on dropped chambered firearms (shared.lua:216-221)
		if ( Time.Now < _nextDropFireAt || Kind != "weapon" || Time.Now - _spawnedAt < 0.08f ) return;
		if ( ZWeaponExactData.TryGet( ItemId, out var wEx ) && wEx.CantFireFromCollision ) return;
		if ( impactSpeed < 250f ) return;
		if ( Game.Random.Int( 1, 45 ) != 1 ) return;

		var def = ZWeaponDatabase.Get( ItemId );
		if ( def is not { IsFirearm: true } ) return;
		ZWeaponItem item = null;
		try { item = Json.Deserialize<ZWeaponItem>( ItemJson ); } catch { }
		if ( item is null || item.FireMode == ZFireMode.Safe ) return;

		// Closed-bolt firearms MUST have a round chambered to negligent-discharge
		bool usesClipDirectly = def.OpenBolt || def.IsRevolver || !def.SupportsChamber;
		if ( usesClipDirectly ? item.Clip <= 0 : !item.Chambered ) return;

		_nextDropFireAt = Time.Now + 0.5f;
		if ( usesClipDirectly )
		{
			item.Clip = Math.Max( 0, item.Clip - 1 );
		}
		else
		{
			item.Chambered = false;
			if ( item.Clip > 0 && !def.BoltAction && !def.ShellReload )
			{
				item.Clip--;
				item.Chambered = true;
			}
		}
		ItemJson = Json.Serialize( item );

		var ammo = ZAmmoDatabase.Get( def.AmmoType ) ?? ZAmmoDatabase.Default;
		var wepAsset = ZGModContent.GetWeaponAsset( def.Id );
		var muzzleRot = wepAsset is not null && wepAsset.RotOffset != default
			? WorldRotation * wepAsset.RotOffset.ToRotation()
			: WorldRotation;
		var dir = muzzleRot.Forward;
		int pellets = Math.Max( 1, def.PelletsOverride ?? ammo.NumPellets );
		float force = def.ForceOverride ?? ammo.Force;
		bool suppressed = item.Suppressed || def.Suppressed;

		DropFireFxRpc( def.Id, suppressed, WorldPosition, muzzleRot, force, pellets, def.FireSound );
		ZBallistics.Fire( Scene, new ZBulletParams
		{
			Origin = WorldPosition + dir * 10f,
			Direction = dir,
			Damage = def.DamageOverride ?? (ammo.Damage > 0f ? ammo.Damage : 25f),
			Force = force,
			Penetration = def.PenetrationOverride ?? ammo.Penetration,
			Diameter = ammo.DiameterMm,
			SpeedMeters = ammo.SpeedMeters,
			Pellets = pellets,
			Spread = 0.02f,
			IsBuckshot = ammo.IsBuckshot,
			IsRubber = ammo.IsRubber,
			IsTranquilizer = ammo.IsTranquilizer,
			WeaponId = def.Id,
			Suppressed = suppressed
		} );
		var rb = GetComponent<Rigidbody>();
		if ( rb.IsValid() ) rb.ApplyImpulse( -dir * 420f + Vector3.Up * 180f );
	}

	public static ZWorldPickup SpawnWeapon( Scene scene, ZWeaponItem item, Vector3 pos, Vector3 vel )
	{
		if ( !Networking.IsHost || item is null || !scene.IsValid() ) return null;
		var def = ZWeaponDatabase.Get( item.WeaponId );
		if ( def is null ) return null;
		float mass = Math.Clamp( def.Weight * 2f, 1.5f, 18f );
		var go = CreateBase( scene, $"Pickup_{def.Id}", mass, pos, vel );
		var p = go.AddComponent<ZWorldPickup>();
		p.Kind = "weapon";
		p.ItemId = def.Id;
		p.DisplayName = def.Name;
		p.ItemJson = Json.Serialize( item );
		go.NetworkSpawn( true, null );
		p.InitializeVisuals();
		return p;
	}

	public static ZWorldPickup SpawnArmor( Scene scene, string armorId, float durability, Vector3 pos, Vector3 vel, bool vomited = false )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var def = ZArmorDatabase.Get( armorId );
		if ( def is null ) return null;
		float mass = def.Slot is ZArmorSlot.Torso or ZArmorSlot.Backpack ? 12f : 4f;
		var go = CreateBase( scene, $"Pickup_{def.Id}", mass, pos, vel );
		var p = go.AddComponent<ZWorldPickup>();
		p.Kind = "armor";
		p.ItemId = def.Id;
		p.DisplayName = def.Name;
		p.Durability = durability > 0f ? durability : def.DurabilityMax;
		p.Vomited = vomited;
		go.NetworkSpawn( true, null );
		p.InitializeVisuals();
		return p;
	}

	public static ZWorldPickup SpawnAmmo( Scene scene, string ammoType, int amount, Vector3 pos, Vector3 vel )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var def = ZAmmoDatabase.Get( ammoType ) ?? ZAmmoDatabase.Default;
		bool unrecognized = ReferenceEquals( def, ZAmmoDatabase.Default )
			&& !string.IsNullOrWhiteSpace( ammoType )
			&& !ammoType.Contains( "9x19", StringComparison.OrdinalIgnoreCase );
		string ammoName = unrecognized ? ammoType.Trim() : def.Name;
		int clampedAmount = Math.Max( 1, amount );
		float mass = Math.Clamp( clampedAmount * 0.15f, 1.5f, 15f );
		var go = CreateBase( scene, "Pickup_Ammo", mass, pos, vel );
		var p = go.AddComponent<ZWorldPickup>();
		p.Kind = "ammo";
		p.ItemId = ammoName;
		p.DisplayName = $"{ammoName} ({clampedAmount})";
		p.Amount = clampedAmount;
		go.NetworkSpawn( true, null );
		p.InitializeVisuals();
		return p;
	}

	private static Vector3 ClampDropPosition( Scene scene, Vector3 pos, Vector3 vel )
	{
		if ( !scene.IsValid() || vel.LengthSquared <= 1f ) return pos;
		var dir = vel.Normal;
		var back = pos - dir * 18f;
		var tr = scene.Trace.Ray( back, pos ).Radius( 3f )
			.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
		if ( tr.Hit && !tr.StartedSolid )
			return tr.HitPosition + tr.Normal * 4f;
		return pos;
	}

	private static GameObject CreateBase( Scene scene, string name, float mass, Vector3 pos, Vector3 vel )
	{
		var go = new GameObject( true, name );
		go.Tags.Add( "pickup" );
		go.WorldPosition = ClampDropPosition( scene, pos, vel );
		go.WorldRotation = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) );
		go.WorldScale = Vector3.One;

		var col = go.AddComponent<BoxCollider>();
		col.Center = Vector3.Zero;
		col.Scale = new Vector3( 8f, 8f, 6f );

		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = Math.Clamp( mass, 1.5f, 20f );
		rb.LinearDamping = 0.8f;
		rb.AngularDamping = 1.2f;
		rb.Velocity = vel;
		return go;
	}

	public bool TryPickup( ZPlayer player )
	{
		if ( !Networking.IsHost || _pickedUp || !player.IsValid() || !player.Organism.IsValid() || !player.Organism.Alive ) return false;
		if ( player.Organism.Handcuffed || player.Organism.Otrub ) return false;

		if ( Kind == "weapon" )
		{
			if ( !player.Inventory.IsValid() ) return false;
			ZWeaponItem item = null;
			try { item = Json.Deserialize<ZWeaponItem>( ItemJson ); } catch { }
			item ??= ZWeaponItem.Create( ItemId, true );
			var given = player.Inventory.Give( ItemId, 0, equip: false, customItem: item );
			if ( given is null ) return false;
			player.ChatNotice( $"Picked up {DisplayName}.", ZNotifyTone.Neutral );
		}
		else if ( Kind == "armor" )
		{
			if ( !player.Armor.IsValid() ) return false;
			if ( !player.Armor.Equip( ItemId, Durability, dropExisting: true, vomited: Vomited ) ) return false;
			player.ChatNotice( $"Equipped {DisplayName}.", ZNotifyTone.Neutral );
		}
		else if ( Kind == "ammo" )
		{
			if ( !player.Inventory.IsValid() ) return false;
			player.Inventory.AddAmmo( ItemId, Amount );
			player.ChatNotice( $"Picked up {DisplayName}.", ZNotifyTone.Neutral );
		}
		else
		{
			return false;
		}

		_pickedUp = true;
		BroadcastPickupSound( Kind, WorldPosition );
		GameObject.Destroy();
		return true;
	}
}
