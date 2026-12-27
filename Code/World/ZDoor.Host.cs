namespace ZCity;

public sealed partial class ZDoor
{
	public static void ResetAll( Scene scene )
	{
		if ( !scene.IsValid() ) return;
		All.RemoveWhere( static d => !d.IsValid() );
		foreach ( var d in All )
		{
			if ( !d.IsValid() || d.Scene != scene ) continue;
			// Do not wake doors that belong to a disabled map root (e.g. zcity_block while on a GMod map)
			if ( d.GameObject.Parent is { Active: false } ) continue;
			d.ResetDoor();
		}
	}

	public void Toggle( ZPlayer user ) => ToggleInternal( user, propagate: true );

	private void ToggleInternal( ZPlayer user, bool propagate )
	{
		if ( !Networking.IsHost || IsBroken ) return;
		EnsureClosedRot();
		var center = GetDoorCenter();

		// Allow picking up an internal door wedge from the side it was placed on (skip when backed by physical ZDoorWedge)
		if ( HasWedge && !HasExternalWedge && user.IsValid() )
		{
			float userSide = Vector3.Dot( user.WorldPosition - center, _closedRot.Forward );
			if ( userSide * _wedgeSide >= -2f && user.WorldPosition.Distance( center ) <= 95f )
			{
				RemoveWedge( user );
				return;
			}
		}

		if ( IsLocked || IsJammed )
		{
			PlayDoorSoundRpc( SndLocked, center, IsMetal );
			user?.ChatNotice( IsJammed ? "This door is jammed shut!" : "The door is locked.", ZNotifyTone.Neutral );
			return;
		}

		bool stealth = user.IsValid() && user.NetInputWalk;
		bool fast = user.IsValid() && !stealth && user.NetInputRun;

		IsOpen = !IsOpen;
		if ( IsOpen && user.IsValid() )
		{
			float side = Vector3.Dot( user.WorldPosition - center, _closedRot.Forward );
			_openDir = side >= 0f ? -1f : 1f;
		}

		if ( stealth )
		{
			_swingSpeed = 3.5f;
			float frac = user.IsValid()
				? Math.Clamp( 1f - MathF.Abs( user.SyncedEyeAngles.pitch ) / 60f, 0.18f, 1f )
				: 0.45f;
			_targetAngle = IsOpen ? OpenAngle * frac : 0f;
		}
		else if ( fast )
		{
			float spdMul = user.IsValid() ? Math.Clamp( user.GetVelocity().Length / 50f, 1.5f, 3.0f ) : 2.2f;
			_swingSpeed = MathF.Max( 16f, 7f * spdMul );
			_targetAngle = IsOpen ? OpenAngle : 0f;
			if ( user.IsValid() )
			{
				if ( user.Organism.IsValid() ) user.Organism.StaminaSubAdd += 5f;
				user.AddCameraPunchRpc( new Angles( 2f, 0f, 0f ) );
				if ( user.Controller.IsValid() && user.Controller.Body.IsValid() && user.Controller.Velocity.WithZ( 0f ).Length < 50f )
				{
					var fwd = user.SyncedEyeAngles.ToRotation().Forward.WithZ( 0f ).Normal;
					user.Controller.Body.Velocity += fwd * 100f;
				}
			}
			PlayDoorSoundRpc( IsOpen ? SndOpen : SndClose, center, IsMetal );
		}
		else
		{
			_swingSpeed = 7f;
			_targetAngle = IsOpen ? OpenAngle : 0f;
			PlayDoorSoundRpc( IsOpen ? SndOpen : SndClose, center, IsMetal );
		}

		if ( propagate )
		{
			var sibling = FindSiblingDoor( 72f );
			if ( sibling.IsValid() && !sibling.IsLocked && !sibling.IsJammed && sibling.IsOpen != IsOpen )
				sibling.ToggleInternal( user, propagate: false );
		}
	}

	/// <summary>Called by physical ZDoorWedge entities so they lock/unlock ONLY the wedge flag without duplicating visuals or wiping nails/tape/map-locks.</summary>
	public void SetExternalWedge( bool wedged )
	{
		if ( !Networking.IsHost || IsBroken ) return;
		HasExternalWedge = wedged;
		if ( wedged )
		{
			IsOpen = false;
			_targetAngle = 0f;
		}
		SyncLockState();
	}

	public void SetLocked( bool locked, bool jammed = false, bool isDuctTape = false )
	{
		if ( !Networking.IsHost || IsBroken ) return;
		var center = GetDoorCenter();
		if ( !locked && !jammed )
		{
			IsMapLocked = false;
			IsNailed = false;
			NailCount = 0;
			TapeHealth = 0f;
			HasWedge = false;
			HasExternalWedge = false;
			SyncLockState();
			PlayDoorSoundRpc( SndUnlocked, center, IsMetal );
			return;
		}

		if ( jammed && isDuctTape )
		{
			ApplyTape( 100f );
			return;
		}

		if ( jammed )
		{
			// Avoid duplicating a physical ZDoorWedge if one is already wedging this door (zero LINQ alloc)
			if ( Scene.IsValid() )
			{
				const float maxSq = 75f * 75f;
				foreach ( var w in Scene.GetAllComponents<ZDoorWedge>() )
				{
					if ( w.IsValid() && w.WorldPosition.DistanceSquared( center ) <= maxSq )
					{
						SetExternalWedge( true );
						return;
					}
				}
			}
			PlaceWedge( null );
			return;
		}

		IsMapLocked = true;
		IsOpen = false;
		_targetAngle = 0f;
		SyncLockState();
		PlayDoorSoundRpc( SndLocked, center, IsMetal );
	}

	public bool AddNail( ZPlayer user, int needed = 2 )
	{
		if ( !Networking.IsHost || IsBroken ) return false;
		var center = GetDoorCenter();
		if ( IsMetal )
		{
			user?.ChatNotice( "Cannot drive nails into a metal door.", ZNotifyTone.Warn );
			return false;
		}
		if ( !IsNailed && NailCount >= needed ) NailCount = 0;
		NailCount++;
		Health += 60f;
		PlayDoorSoundRpc( SndNail, center, IsMetal );
		if ( NailCount >= needed )
		{
			IsOpen = false;
			_targetAngle = 0f;
			IsNailed = true;
			SyncLockState();
			PlayDoorSoundRpc( SndLocked, center, IsMetal );
			user?.ChatNotice( "Nailed the door shut!", ZNotifyTone.Good );
			return true;
		}
		user?.ChatNotice( $"Drove nail ({NailCount}/{needed}).", ZNotifyTone.Info );
		return false;
	}

	public bool RemoveNail( ZPlayer user )
	{
		if ( !Networking.IsHost || IsBroken || (NailCount <= 0 && !IsNailed) ) return false;
		var center = GetDoorCenter();
		NailCount = Math.Max( 0, NailCount - 1 );
		Health = MathF.Max( 40f, Health - 60f );
		if ( NailCount <= 0 ) IsNailed = false;
		SyncLockState();
		PlayDoorSoundRpc( SndNailPull, center, IsMetal );
		if ( !IsNailed )
		{
			PlayDoorSoundRpc( SndUnlocked, center, IsMetal );
			user?.ChatNotice( "Pulled the last nail from the door.", ZNotifyTone.Good );
		}
		else
		{
			user?.ChatNotice( $"Pulled a nail ({NailCount} remaining).", ZNotifyTone.Info );
		}
		return true;
	}

	public void ApplyTape( float amount = 100f )
	{
		if ( !Networking.IsHost || IsBroken || amount <= 0f ) return;
		TapeHealth = Math.Clamp( TapeHealth + amount, 0f, 100f );
		IsOpen = false;
		_targetAngle = 0f;
		SyncLockState();
		PlayDoorSoundRpc( SndDuctTape, GetDoorCenter(), IsMetal );
	}

	public bool CutTape( float amount = 34f, ZPlayer user = null )
	{
		if ( !Networking.IsHost || IsBroken || TapeHealth <= 0f ) return false;
		TapeHealth = MathF.Max( 0f, TapeHealth - MathF.Max( 1f, amount ) );
		SyncLockState();
		var center = GetDoorCenter();
		PlayDoorSoundRpc( SndTapeTear, center, IsMetal );
		if ( TapeHealth <= 0f )
		{
			PlayDoorSoundRpc( SndUnlocked, center, IsMetal );
			user?.ChatNotice( "Cut through the duct tape!", ZNotifyTone.Good );
		}
		return true;
	}

	public bool PlaceWedge( ZPlayer user, bool propagate = true )
	{
		if ( !Networking.IsHost || IsBroken ) return false;
		EnsureClosedRot();
		var center = GetDoorCenter();
		HasWedge = true;
		_wedgeSide = user.IsValid()
			? (Vector3.Dot( user.WorldPosition - center, _closedRot.Forward ) >= 0f ? 1f : -1f)
			: 1f;
		IsOpen = false;
		_targetAngle = 0f;
		SyncLockState();
		PlayDoorSoundRpc( SndJamWedge, center, IsMetal );

		if ( propagate )
		{
			var sibling = FindSiblingDoor( 65f );
			if ( sibling.IsValid() && !sibling.HasWedge )
				sibling.PlaceWedge( user, propagate: false );
		}
		return true;
	}

	public bool RemoveWedge( ZPlayer user, bool playHardSound = false, bool propagate = true )
	{
		if ( !Networking.IsHost || !HasWedge ) return false;
		HasWedge = false;
		SyncLockState();
		var center = GetDoorCenter();
		PlayDoorSoundRpc( playHardSound ? SndJamChip : SndJamWedge, center, IsMetal );
		if ( !IsLocked ) PlayDoorSoundRpc( SndUnlocked, center, IsMetal );

		if ( user.IsValid() && user.Inventory.IsValid() )
		{
			user.Inventory.Give( "weapon_hg_jam", 0, equip: true );
			user.ChatNotice( "Picked up door wedge.", ZNotifyTone.Info );
		}
		if ( propagate )
		{
			var sibling = FindSiblingDoor( 65f );
			if ( sibling.IsValid() && sibling.HasWedge )
				sibling.RemoveWedge( null, playHardSound, propagate: false );
		}
		return true;
	}

	public void Kick( ZPlayer kicker, float dmg, Vector3 dir )
	{
		if ( !Networking.IsHost || IsBroken ) return;
		EnsureClosedRot();
		var center = GetDoorCenter();
		ZBotController.ReportSoundEvent( Scene, center, 650f, ZBotSoundKind.DoorBreach, kicker );

		// Exact sv_legkick.lua:178-206: ALWAYS deduct HP (200 base, 1x metal / 2x wood) with no double metal halving
		DamageDoor( dmg * (IsMetal ? 1f : 2f), kicker?.GameObject, dir, launchSpeed: 125f, skipMetalScale: true );
		if ( IsBroken ) return;

		if ( !IsLocked && !IsJammed )
		{
			if ( !IsOpen )
			{
				IsOpen = true;
				_openDir = Vector3.Dot( dir, _closedRot.Forward ) >= 0f ? 1f : -1f;
				_targetAngle = OpenAngle;
				_swingSpeed = 35f; // 5x FastOpenDoor swing speed
				PlayDoorSoundRpc( SndKickOpen, center, IsMetal );
				if ( kicker.IsValid() )
				{
					if ( kicker.Organism.IsValid() ) kicker.Organism.StaminaSubAdd += 5f;
					kicker.AddCameraPunchRpc( new Angles( 2f, 0f, 0f ) );
				}
			}
			else
			{
				// Kicking an open unlocked door slams it shut (2x FastOpenDoor)
				IsOpen = false;
				_targetAngle = 0f;
				_swingSpeed = 14f;
				PlayDoorSoundRpc( SndKick, center, IsMetal );
				PlayDoorSoundRpc( SndClose, center, IsMetal );
			}
			return;
		}

		PlayDoorSoundRpc( SndKick, center, IsMetal );
	}

	public void DamageDoor( float amount, GameObject attacker, Vector3 dir, float launchSpeed = 165f, bool skipMetalScale = false )
	{
		if ( !Networking.IsHost || IsBroken || amount <= 0f ) return;
		Health -= amount * (!skipMetalScale && IsMetal ? 0.5f : 1f);

		// ent_hg_jam/init.lua:30: 1/5 chance for bullets/blasts/kicks to dislodge a door wedge
		if ( HasWedge && amount >= 8f && Game.Random.Int( 1, 5 ) == 1 )
			RemoveWedge( null, playHardSound: true );

		if ( Health <= 0f )
		{
			BlastOpen( dir, launchSpeed );
			return;
		}
		if ( IsJammed && Time.Now >= _nextChipSnd )
		{
			_nextChipSnd = Time.Now + 0.14f;
			PlayDoorSoundRpc( SndJamChip, GetDoorCenter(), IsMetal );
		}
	}

	public void BlastOpen( Vector3 dir, float launchSpeed = 165f )
	{
		if ( !Networking.IsHost || IsBroken ) return;
		EnsureClosedRot();
		var center = GetDoorCenter();
		IsBroken = true;
		IsMapLocked = IsNailed = HasWedge = HasExternalWedge = false;
		TapeHealth = 0f;
		NailCount = 0;
		SyncLockState();
		PlayDoorSoundRpc( SndBlast, center, IsMetal );
		ZBotController.ReportSoundEvent( Scene, center, 900f, ZBotSoundKind.DoorBreach, null );

		// Exact hgBlastThatDoor: spawn a flying physics clone of the door leaf off its hinges!
		var srcMr = GetComponentInChildren<ModelRenderer>( true );
		if ( srcMr.IsValid() && srcMr.Model is not null )
		{
			var debris = new GameObject( true, "ZBrokenDoor" );
			debris.Tags.Add( "debris" );
			debris.WorldTransform = new Transform( srcMr.WorldPosition + Vector3.Up * 1f, srcMr.WorldRotation, srcMr.WorldScale * 0.92f );
			var mr = debris.AddComponent<ModelRenderer>();
			mr.Model = srcMr.Model;
			mr.MaterialOverride = srcMr.MaterialOverride;
			mr.Tint = srcMr.Tint;
			var srcBox = GetComponent<BoxCollider>();
			var col = debris.AddComponent<BoxCollider>();
			if ( srcBox.IsValid() )
			{
				col.Center = srcMr.GameObject == GameObject
					? srcBox.Center
					: srcMr.WorldTransform.PointToLocal( GameObject.WorldTransform.PointToWorld( srcBox.Center ) );
				col.Scale = srcBox.Scale;
			}
			else
			{
				col.Center = srcMr.Model.Bounds.Center;
				col.Scale = srcMr.Model.Bounds.Size;
			}
			var rb = debris.AddComponent<Rigidbody>();
			rb.MassOverride = IsMetal ? 65f : 32f;
			rb.AngularDamping = 0.3f;
			var launch = (dir.LengthSquared > 0.01f ? dir.Normal : _closedRot.Forward);
			float spd = Math.Clamp( launchSpeed, 40f, 1000f );
			rb.Velocity = launch * spd + Vector3.Up * MathF.Min( 65f, spd * 0.4f );
			rb.AngularVelocity = Vector3.Random * 4.5f;
			debris.AddComponent<ZBrokenDoorDebris>();
			var life = debris.AddComponent<ZAutoDestroy>();
			life.Lifetime = 22f;
			debris.NetworkSpawn( true, null );
			_brokenClone = debris;

			PlayBlastFxRpc( center, launch, IsMetal );
		}
		// Keep ZDoor GameObject enabled so OnUpdate & RPCs replicate hidden/restored state cleanly to all clients
		ApplyBrokenStateVisual( true );
		BroadcastBrokenVisualRpc( true );
	}

	public void ResetDoor()
	{
		if ( _brokenClone.IsValid() ) _brokenClone.Destroy();
		_brokenClone = null;
		if ( _wedgeVisual.IsValid() ) _wedgeVisual.Destroy();
		_wedgeVisual = null;
		EnsureClosedRot();
		Health = _initialHealth > 0f ? _initialHealth : 200f;
		NailCount = 0;
		IsBroken = false;
		IsOpen = false;
		IsMapLocked = _initialMapLocked;
		IsNailed = false;
		TapeHealth = 0f;
		HasWedge = false;
		HasExternalWedge = false;
		SyncLockState();
		_openDir = 1f;
		_targetAngle = 0f;
		_swingSpeed = 7f;
		_currentAngle = 0f;
		WorldRotation = _closedRot;
		GameObject.Enabled = true;
		ApplyBrokenStateVisual( false );
		if ( Networking.IsHost ) BroadcastBrokenVisualRpc( false );
	}
}

public sealed partial class ZExplosiveProp
{
	public void ResetProp()
	{
		if ( !_initialized ) { _initialHealth = Health; _initialTransform = WorldTransform; _initialized = true; }
		IsExploded = false;
		Health = _initialHealth;
		WorldTransform = _initialTransform;
		var rb = GetComponent<Rigidbody>( true );
		if ( rb.IsValid() ) { rb.Velocity = Vector3.Zero; rb.AngularVelocity = Vector3.Zero; }
		if ( IsFireBarrel )
		{
			var leak = GetComponent<ZGasLeak>( true );
			if ( leak.IsValid() )
			{
				leak.IsLeaking = false;
				leak.SyncedHoles = "";
				leak.Destroy();
			}
			GameObject.AddComponent<ZGasLeak>();
		}
		GameObject.Enabled = true;
		ApplyExplodedStateVisual( false );
		if ( Networking.IsHost ) BroadcastExplodedVisualRpc( false, resetLeak: true );
	}

	public static void ResetAll( Scene scene )
	{
		if ( !scene.IsValid() ) return;
		All.RemoveWhere( static p => !p.IsValid() );
		foreach ( var p in All )
		{
			if ( !p.IsValid() || p.Scene != scene ) continue;
			if ( p.GameObject.Parent is { Active: false } ) continue;
			p.ResetProp();
		}
	}

	public void TakeHit( float dmg, GameObject attacker, bool isBurn = false, bool isBlast = false )
	{
		if ( !Networking.IsHost || IsExploded || dmg <= 0f ) return;

		// Exact sv_explosives.lua:348-358: in non-Coop modes, bullets only puncture ZGasLeak holes;
		// only fire (isBurn) or explosions (isBlast) cook off / detonate fuel barrels!
		bool isCoop = ZGameManager.Current.IsValid() && ZGameManager.Current.ModeId == ZGameModeId.Coop;
		if ( IsFireBarrel && !isCoop && !isBurn && !isBlast )
			return;

		var leak = GetComponent<ZGasLeak>();
		if ( IsFireBarrel && leak.IsValid() && leak.Volume <= 0.5f )
			return;

		float effDmg = isBurn ? (dmg / 12.5f) : isBlast ? (dmg / 0.5f) : dmg;
		Health -= effDmg;
		if ( Health <= 0f )
		{
			IsExploded = true;
			float volScale = IsFireBarrel && leak.IsValid() ? Math.Clamp( leak.Volume / 28f, 0.35f, 1.25f ) : 1f;
			var blastOrigin = WorldPosition + Vector3.Up * 20f;
			ZBlastUtil.Detonate( Scene, blastOrigin, BlastRadius * volScale, 95f * volScale, (int)(360 * volScale), attacker, "explosive_prop", ignite: IsFireBarrel );
			ZBloodSystem.IgniteGasNear( Scene, blastOrigin, BlastRadius * volScale, attacker );
			if ( leak.IsValid() ) leak.IsLeaking = false;
			ApplyExplodedStateVisual( true );
			BroadcastExplodedVisualRpc( true, resetLeak: false );
		}
	}
}

public sealed partial class ZLootProp
{
	public List<ZLootItem> Loot { get; } = new();

	private float _health;
	private bool _healthInit;
	private Transform _initialTransform;
	private bool _initialTransformCaptured;

	private float EffectiveMaxHealth =>
		PropMaxHealth > 0f ? PropMaxHealth
		: (!IsMapProp && CatalogIndex >= 0 ? ZLootPropCatalog.GetByIndex( CatalogIndex ).MaxHealth : 0f);

	private void CaptureInitialState()
	{
		_initialTransform = WorldTransform;
		_initialTransformCaptured = true;
		float maxHp = EffectiveMaxHealth;
		if ( maxHp > 0f && !_healthInit )
		{
			_health = maxHp;
			_healthInit = true;
		}
	}

	public void EnsureLootGenerated( ZPlayer opener )
	{
		if ( !Networking.IsHost || WasOpened || IsBroken ) return;
		WasOpened = true;
		Loot.Clear();
		var gm = ZGameManager.Current;
		var mode = gm.IsValid() ? gm.ModeId : ZGameModeId.Homicide;
		var sub = gm.IsValid() ? gm.HomicideSubMode : ZHomicideSubMode.Standard;
		float elapsed = gm.IsValid() && gm.RoundStartTime > 0f ? MathF.Max( 0f, Time.Now - gm.RoundStartTime ) : 0f;
		var rolled = ZLootTables.RollContainerItems( opener, mode, sub, LootSize, LootCategory, elapsed );
		if ( rolled is { Count: > 0 } )
			Loot.AddRange( rolled );
	}

	public void TakeDamage( float dmg, ZPlayer attacker )
	{
		if ( !Networking.IsHost || IsBroken || dmg <= 0f ) return;
		float maxHp = EffectiveMaxHealth;
		if ( maxHp <= 0f ) return;
		if ( !_healthInit )
		{
			_health = maxHp;
			_healthInit = true;
		}
		_health -= dmg;
		if ( _health <= 0f )
			BreakProp( attacker );
	}

	public void BreakProp( ZPlayer attacker )
	{
		if ( !Networking.IsHost || IsBroken ) return;
		EnsureLootGenerated( attacker );
		var center = GetCenter();

		if ( Scene.IsValid() && Loot.Count > 0 )
		{
			for ( int i = 0; i < Loot.Count; i++ )
			{
				var item = Loot[i];
				if ( item is null ) continue;
				var pos = center + new Vector3( Game.Random.Float( -10f, 10f ), Game.Random.Float( -10f, 10f ), 6f );
				var vel = new Vector3( Game.Random.Float( -55f, 55f ), Game.Random.Float( -55f, 55f ), Game.Random.Float( 45f, 105f ) );
				if ( item.Kind == "weapon" )
				{
					ZWeaponItem wi = null;
					if ( !string.IsNullOrEmpty( item.ItemJson ) )
					{
						try { wi = Json.Deserialize<ZWeaponItem>( item.ItemJson ); } catch { }
					}
					wi ??= ZWeaponItem.Create( item.Id, loaded: true );
					if ( wi is not null )
						ZWorldPickup.SpawnWeapon( Scene, wi, pos, vel );
				}
				else if ( item.Kind == "armor" )
				{
					ZWorldPickup.SpawnArmor( Scene, item.Id, item.Durability, pos, vel, item.Vomited );
				}
				else if ( item.Kind == "ammo" && item.Amount > 0 )
				{
					ZWorldPickup.SpawnAmmo( Scene, item.Id, item.Amount, pos, vel );
				}
			}
		}

		Loot.Clear();
		IsBroken = true;
		if ( Scene.IsValid() )
			ZPlayer.NotifyLootTargetClosed( Scene, GameObject.Id );
		BroadcastBreakFxRpc( center, PropMaterialKind );
		ApplyBrokenVisual( true );
		BroadcastBrokenVisualRpc( true );

		if ( !IsMapProp )
		{
			var ad = GetComponent<ZAutoDestroy>() ?? GameObject.AddComponent<ZAutoDestroy>();
			ad.Lifetime = 0.35f;
		}
	}

	public void ResetMapProp()
	{
		if ( !Networking.IsHost ) return;
		WasOpened = false;
		IsBroken = false;
		Loot.Clear();
		_health = PropMaxHealth;
		_healthInit = PropMaxHealth > 0f;
		if ( _initialTransformCaptured )
			WorldTransform = _initialTransform;
		var rb = GetComponent<Rigidbody>( true );
		if ( rb.IsValid() )
		{
			rb.Velocity = Vector3.Zero;
			rb.AngularVelocity = Vector3.Zero;
		}
		GameObject.Enabled = true;
		ApplyBrokenVisual( false );
		if ( Networking.IsHost ) BroadcastBrokenVisualRpc( false );
	}
}

public static class ZLootSpawner
{
	public const int MaxActiveMapPickups = 12;
	public const int InitialLootPropCount = 30;
	public const float PeriodicLootPropInterval = 60f;
	public const int MaxActiveLootProps = 60;

	public static void ClearAllLootProps( Scene scene )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;
		var all = scene.GetAllComponents<ZLootProp>().ToArray();
		for ( int i = 0; i < all.Length; i++ )
		{
			var p = all[i];
			if ( !p.IsValid() ) continue;
			if ( p.GameObject.Parent is { Active: false } ) continue;
			if ( p.IsMapProp )
			{
				p.ResetMapProp();
			}
			else
			{
				p.GameObject.Enabled = false;
				p.GameObject.Destroy();
			}
		}
	}

	private static bool IsBadFloorSurface( SceneTraceResult tr )
	{
		if ( !tr.Hit || tr.StartedSolid || tr.Normal.z < 0.78f ) return true;
		if ( tr.GameObject is { } hitGo )
		{
			if ( hitGo.Tags.Has( "water" ) || hitGo.Tags.Has( "player" ) || hitGo.Tags.Has( "ragdoll" )
				|| hitGo.Tags.Has( "corpse" ) || hitGo.Tags.Has( "pickup" ) || hitGo.Tags.Has( "lootprop" ) )
				return true;
			var n = hitGo.Name;
			if ( !string.IsNullOrEmpty( n ) && (n.Contains( "sky", StringComparison.OrdinalIgnoreCase ) || n.Contains( "water", StringComparison.OrdinalIgnoreCase )) )
				return true;
		}
		var surf = tr.Surface?.ResourceName;
		if ( !string.IsNullOrEmpty( surf )
			&& (surf.Contains( "water", StringComparison.OrdinalIgnoreCase )
				|| surf.Contains( "slime", StringComparison.OrdinalIgnoreCase )
				|| surf.Contains( "sky", StringComparison.OrdinalIgnoreCase )
				|| surf.Contains( "nodraw", StringComparison.OrdinalIgnoreCase )) )
			return true;
		return false;
	}

	private static bool TrySampleFloorPoint( Scene scene, Vector3 start, float downDist, out Vector3 floorPos )
	{
		floorPos = Vector3.Zero;
		var tr = scene.Trace.Ray( start, start + Vector3.Down * downDist )
			.WithoutTags( "player", "ragdoll", "corpse", "pickup", "weapon", "localweapon", "effect", "trigger", "lootprop" )
			.Run();
		if ( IsBadFloorSurface( tr ) ) return false;

		var headTr = scene.Trace.Ray( tr.HitPosition + Vector3.Up * 2f, tr.HitPosition + Vector3.Up * 76f )
			.WithoutTags( "player", "ragdoll", "corpse", "pickup", "weapon", "localweapon", "effect", "trigger", "lootprop" )
			.Run();
		if ( headTr.Hit || headTr.StartedSolid ) return false;

		floorPos = tr.HitPosition;
		return true;
	}

	private static bool TryValidateLootPropPlacement(
		Scene scene,
		Vector3 floorPos,
		ZLootPropDef def,
		List<(Vector3 Pos, float Radius)> placed,
		List<Vector3> doorCenters,
		List<Vector3> playerSpawns )
	{
		var sz = def.BoundsSize;
		float rad = def.HorizontalRadius;
		var centerPos = floorPos + Vector3.Up * (sz.z * 0.5f + 0.5f);

		for ( int i = 0; i < doorCenters.Count; i++ )
		{
			if ( doorCenters[i].WithZ( 0f ).DistanceSquared( floorPos.WithZ( 0f ) ) < 56f * 56f
				&& MathF.Abs( doorCenters[i].z - centerPos.z ) < 80f )
				return false;
		}
		for ( int i = 0; i < playerSpawns.Count; i++ )
		{
			if ( playerSpawns[i].WithZ( 0f ).DistanceSquared( floorPos.WithZ( 0f ) ) < 44f * 44f
				&& MathF.Abs( playerSpawns[i].z - floorPos.z ) < 64f )
				return false;
		}
		for ( int i = 0; i < placed.Count; i++ )
		{
			float minDist = rad + placed[i].Radius + 4f;
			if ( MathF.Abs( placed[i].Pos.z - floorPos.z ) < 64f
				&& placed[i].Pos.WithZ( 0f ).DistanceSquared( floorPos.WithZ( 0f ) ) < minDist * minDist )
				return false;
		}

		// Clearance hull trace slightly shrunk and lifted off the floor so angled props don't embed in walls/ceilings
		var halfExt = new Vector3(
			MathF.Max( sz.x * 0.45f, 2f ),
			MathF.Max( sz.y * 0.45f, 2f ),
			MathF.Max( sz.z * 0.45f, 2f ) );
		var hull = new BBox( -halfExt, halfExt );
		var boxStart = floorPos + Vector3.Up * (halfExt.z + 2.5f);
		var boxTr = scene.Trace.Box( hull, boxStart, boxStart )
			.WithoutTags( "player", "ragdoll", "corpse", "pickup", "weapon", "localweapon", "effect", "trigger", "lootprop" )
			.Run();
		if ( boxTr.Hit || boxTr.StartedSolid ) return false;

		return true;
	}

	private static int PickCatalogIndex( string preferCategory = null )
	{
		var props = ZLootPropCatalog.SpawnableProps;
		if ( !string.IsNullOrEmpty( preferCategory ) )
		{
			var matches = new List<int>();
			for ( int i = 0; i < props.Length; i++ )
			{
				if ( string.Equals( props[i].Category, preferCategory, StringComparison.OrdinalIgnoreCase ) )
					matches.Add( i );
			}
			if ( matches.Count > 0 )
				return matches[Game.Random.Int( 0, matches.Count - 1 )];
		}
		return Game.Random.Int( 0, props.Length - 1 );
	}

	private static void Shuffle<T>( List<T> list )
	{
		for ( int i = list.Count - 1; i > 0; i-- )
		{
			int j = Game.Random.Int( 0, i );
			(list[i], list[j]) = (list[j], list[i]);
		}
	}

	private static List<Vector3> CollectCandidateFloorPoints(
		Scene scene,
		out List<Vector3> doorCenters,
		out List<Vector3> playerSpawns )
	{
		var seeds = new List<Vector3>();
		playerSpawns = new List<Vector3>();
		doorCenters = new List<Vector3>();

		foreach ( var sp in scene.GetAllComponents<ZSpawnPoint>() )
		{
			if ( !sp.IsValid() || !sp.Active ) continue;
			if ( sp.GameObject.Parent is { Active: false } ) continue;
			seeds.Add( sp.WorldPosition + Vector3.Up * 16f );
			if ( sp.Kind is ZSpawnKind.Player or ZSpawnKind.TeamA or ZSpawnKind.TeamB or ZSpawnKind.RiotLaw
				or ZSpawnKind.RiotRioter or ZSpawnKind.GangBloodz or ZSpawnKind.GangGroove or ZSpawnKind.Hl2Rebel or ZSpawnKind.Hl2Combine )
				playerSpawns.Add( sp.WorldPosition );
		}
		foreach ( var sp in scene.GetAllComponents<SpawnPoint>() )
		{
			if ( !sp.IsValid() || !sp.Active ) continue;
			if ( sp.GameObject.Parent is { Active: false } ) continue;
			seeds.Add( sp.WorldPosition + Vector3.Up * 16f );
			playerSpawns.Add( sp.WorldPosition );
		}
		foreach ( var d in ZDoor.All )
		{
			if ( !d.IsValid() || d.Scene != scene || d.IsBroken ) continue;
			if ( d.GameObject.Parent is { Active: false } ) continue;
			doorCenters.Add( d.GetDoorCenter() );
		}

		if ( seeds.Count == 0 )
		{
			var mi = scene.GetAllComponents<MapInstance>().FirstOrDefault( m => m.IsValid() && m.IsLoaded );
			seeds.Add( mi.IsValid() ? mi.Bounds.Center + Vector3.Up * 32f : Vector3.Up * 32f );
		}

		var rawFloors = new List<Vector3>( 320 );

		// NavMesh sweep across near/mid/far radii when available
		if ( scene.NavMesh is { IsEnabled: true } )
		{
			float[] radii = [450f, 1300f, 3000f];
			int navAdded = 0;
			for ( int attempt = 0; attempt < 220 && navAdded < 140; attempt++ )
			{
				var seed = seeds[Game.Random.Int( 0, seeds.Count - 1 )];
				float rad = radii[attempt % radii.Length];
				var navPt = scene.NavMesh.GetRandomPoint( seed, rad );
				if ( navPt.HasValue && TrySampleFloorPoint( scene, navPt.Value + Vector3.Up * 48f, 160f, out var fl ) )
				{
					rawFloors.Add( fl );
					seeds.Add( fl + Vector3.Up * 16f );
					navAdded++;
				}
			}
		}

		// Exact GitHub MakeRandomSpawns random walk (sv_lootspawn.lua:471-506)
		for ( int i = 0; i < 350; i++ )
		{
			var origin = seeds[Game.Random.Int( 0, seeds.Count - 1 )];
			var off = new Vector3(
				Game.Random.Float( -1600f, 1600f ),
				Game.Random.Float( -1600f, 1600f ),
				Game.Random.Int( 1, 8 ) == 1 ? Game.Random.Float( 120f, 360f ) : 0f );
			var start = origin + off;
			if ( TrySampleFloorPoint( scene, start, 512f, out var fl ) )
			{
				rawFloors.Add( fl );
				if ( seeds.Count < 450 )
					seeds.Add( fl + Vector3.Up * 16f );
			}
		}

		// Keep snapped original seed positions as guaranteed fallback
		for ( int i = 0; i < Math.Min( seeds.Count, 80 ); i++ )
		{
			if ( TrySampleFloorPoint( scene, seeds[i] + Vector3.Up * 32f, 256f, out var fl ) )
				rawFloors.Add( fl );
		}

		Shuffle( rawFloors );

		// Deduplicate with primary 135u spacing, then relax to 85u if map is compact
		var dedup = new List<Vector3>( rawFloors.Count );
		static bool FarEnough( List<Vector3> pts, Vector3 p, float minDist )
		{
			float sq = minDist * minDist;
			for ( int k = 0; k < pts.Count; k++ )
			{
				if ( MathF.Abs( pts[k].z - p.z ) < 64f && pts[k].WithZ( 0f ).DistanceSquared( p.WithZ( 0f ) ) < sq )
					return false;
			}
			return true;
		}

		for ( int i = 0; i < rawFloors.Count; i++ )
		{
			if ( FarEnough( dedup, rawFloors[i], 135f ) )
				dedup.Add( rawFloors[i] );
		}
		if ( dedup.Count < 40 )
		{
			for ( int i = 0; i < rawFloors.Count; i++ )
			{
				if ( FarEnough( dedup, rawFloors[i], 85f ) )
					dedup.Add( rawFloors[i] );
			}
		}

		Shuffle( dedup );
		return dedup;
	}

	private static List<(Vector3 Pos, float Radius)> CollectExistingPropBounds( Scene scene )
	{
		var list = new List<(Vector3 Pos, float Radius)>();
		foreach ( var p in ZLootProp.GetAllInScene( scene ) )
		{
			if ( !p.IsValid() || p.IsBroken ) continue;
			float rad = !p.IsMapProp && p.CatalogIndex >= 0
				? ZLootPropCatalog.GetByIndex( p.CatalogIndex ).HorizontalRadius
				: 24f;
			list.Add( (p.WorldPosition, rad) );
		}
		return list;
	}

	public static void SpawnInitialLootProps( Scene scene, ZGameModeId mode, ZHomicideSubMode sub )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;
		ClearAllLootProps( scene );
		if ( !ZLootTables.ModeHasLootProps( mode, sub ) ) return;

		var candidates = CollectCandidateFloorPoints( scene, out var doorCenters, out var playerSpawns );
		var placed = CollectExistingPropBounds( scene );
		int spawned = 0;
		int clusters = 0;

		void TrySpawnAtAnchor( Vector3 anchorFloor, bool allowCluster )
		{
			int remaining = InitialLootPropCount - spawned;
			if ( remaining <= 0 ) return;

			int clusterSize = 1;
			if ( allowCluster && remaining > 1 )
			{
				float cr = Game.Random.Float();
				clusterSize = cr < 0.65f ? 1 : (cr < 0.88f ? 2 : 3);
				clusterSize = Math.Min( clusterSize, remaining );
			}

			int anchorIdx = PickCatalogIndex();
			var anchorDef = ZLootPropCatalog.GetByIndex( anchorIdx );
			if ( !TryValidateLootPropPlacement( scene, anchorFloor, anchorDef, placed, doorCenters, playerSpawns ) )
				return;

			float baseYaw = Game.Random.Float( 0f, 360f );
			SpawnLootPropEntity( scene, anchorIdx, anchorFloor, baseYaw );
			placed.Add( (anchorFloor, anchorDef.HorizontalRadius) );
			spawned++;
			clusters++;

			for ( int c = 1; c < clusterSize && spawned < InitialLootPropCount; c++ )
			{
				string prefCat = Game.Random.Float() < 0.35f ? anchorDef.Category : null;
				int compIdx = PickCatalogIndex( prefCat );
				var compDef = ZLootPropCatalog.GetByIndex( compIdx );

				for ( int att = 0; att < 10; att++ )
				{
					float ang = Game.Random.Float( 0f, MathF.PI * 2f );
					float dist = anchorDef.HorizontalRadius + compDef.HorizontalRadius + Game.Random.Float( 8f, 34f );
					var off = new Vector3( MathF.Cos( ang ) * dist, MathF.Sin( ang ) * dist, 0f );

					// Horizontal ray must be unobstructed from anchor center to companion center
					var rayStart = anchorFloor + Vector3.Up * 18f;
					var hTr = scene.Trace.Ray( rayStart, rayStart + off )
						.WithoutTags( "player", "ragdoll", "corpse", "pickup", "weapon", "localweapon", "effect", "trigger", "lootprop" )
						.Run();
					if ( hTr.Hit ) continue;

					var floorProbe = anchorFloor + off + Vector3.Up * 48f;
					if ( !TrySampleFloorPoint( scene, floorProbe, 96f, out var compFloor ) ) continue;
					if ( MathF.Abs( compFloor.z - anchorFloor.z ) > 48f ) continue;
					if ( !TryValidateLootPropPlacement( scene, compFloor, compDef, placed, doorCenters, playerSpawns ) ) continue;

					float compYaw = Game.Random.Float() < 0.25f
						? Game.Random.Float( 0f, 360f )
						: baseYaw + Game.Random.Float( -22f, 22f );
					SpawnLootPropEntity( scene, compIdx, compFloor, compYaw );
					placed.Add( (compFloor, compDef.HorizontalRadius) );
					spawned++;
					break;
				}
			}
		}

		// Primary pass over shuffled well-spaced floor points
		for ( int i = 0; i < candidates.Count && spawned < InitialLootPropCount; i++ )
			TrySpawnAtAnchor( candidates[i], allowCluster: true );

		// Fallback pass with tighter 72u spacing around candidates & placed points to reliably reach 30 props on smaller maps
		if ( spawned < InitialLootPropCount )
		{
			var fallbackOrigins = new List<Vector3>( candidates );
			for ( int i = 0; i < placed.Count; i++ ) fallbackOrigins.Add( placed[i].Pos );
			if ( fallbackOrigins.Count == 0 ) fallbackOrigins.Add( Vector3.Up * 16f );

			for ( int att = 0; att < 180 && spawned < InitialLootPropCount; att++ )
			{
				var basePt = fallbackOrigins[Game.Random.Int( 0, fallbackOrigins.Count - 1 )];
				var jitter = new Vector3( Game.Random.Float( -260f, 260f ), Game.Random.Float( -260f, 260f ), Game.Random.Float( 16f, 64f ) );
				if ( !TrySampleFloorPoint( scene, basePt + jitter, 256f, out var fl ) ) continue;
				bool tooClose = false;
				for ( int k = 0; k < placed.Count; k++ )
				{
					if ( MathF.Abs( placed[k].Pos.z - fl.z ) < 48f && placed[k].Pos.WithZ( 0f ).DistanceSquared( fl.WithZ( 0f ) ) < 72f * 72f )
					{
						tooClose = true;
						break;
					}
				}
				if ( !tooClose )
					TrySpawnAtAnchor( fl, allowCluster: true );
			}
		}

		// Last-resort pass ignoring 72u anchor spacing (still strictly respecting BoxCollider & prop overlap)
		if ( spawned < InitialLootPropCount )
		{
			for ( int i = 0; i < candidates.Count && spawned < InitialLootPropCount; i++ )
				TrySpawnAtAnchor( candidates[i], allowCluster: false );
		}

		Log.Info( $"[ZCity] Spawned {spawned}/{InitialLootPropCount} loot props ({clusters} clusters) for {mode}/{sub}." );
	}

	public static bool TrySpawnPeriodicLootProp( Scene scene, ZGameModeId mode, ZHomicideSubMode sub )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return false;
		if ( !ZLootTables.ModeHasLootProps( mode, sub ) ) return false;

		int dynamicCount = 0;
		foreach ( var p in ZLootProp.GetAllInScene( scene ) )
		{
			if ( p.IsValid() && !p.IsMapProp && !p.IsBroken )
				dynamicCount++;
		}
		if ( dynamicCount >= MaxActiveLootProps ) return false;

		var aliveEyes = new List<Vector3>();
		foreach ( var ply in ZPlayer.GetAllInScene( scene ) )
		{
			if ( ply.IsValid() && ply.Organism is { Alive: true } )
				aliveEyes.Add( ply.GetEyeTransform().Position );
		}

		var doorCenters = new List<Vector3>();
		foreach ( var d in ZDoor.All )
		{
			if ( d.IsValid() && d.Scene == scene && !d.IsBroken && d.GameObject.Parent is not { Active: false } )
				doorCenters.Add( d.GetDoorCenter() );
		}

		var placed = CollectExistingPropBounds( scene );
		var emptySpawns = new List<Vector3>();

		bool IsVisibleToAnyPlayer( Vector3 spot )
		{
			var target = spot + Vector3.Up * 24f;
			for ( int i = 0; i < aliveEyes.Count; i++ )
			{
				var eye = aliveEyes[i];
				if ( eye.DistanceSquared( target ) > 500f * 500f ) continue;
				var visTr = scene.Trace.Ray( target, eye )
					.WithoutTags( "player", "ragdoll", "corpse", "pickup", "weapon", "localweapon", "effect", "trigger", "lootprop" )
					.Run();
				if ( !visTr.Hit ) return true;
			}
			return false;
		}

		// Exact GitHub Boxes Think player-anchored random walk (sv_lootspawn.lua:614-644)
		for ( int attempt = 0; attempt < 16; attempt++ )
		{
			Vector3 floorPos = Vector3.Zero;
			bool gotFloor = false;
			if ( aliveEyes.Count > 0 && attempt < 12 )
			{
				var startEye = aliveEyes[Game.Random.Int( 0, aliveEyes.Count - 1 )];
				var cur = startEye;
				for ( int bounce = 0; bounce < 8; bounce++ )
				{
					var rnd = new Vector3(
						Game.Random.Float( -1024f, 1024f ),
						Game.Random.Float( -1024f, 1024f ),
						bounce == 0 ? 0f : Game.Random.Float( -256f, 256f ) );
					var tr = scene.Trace.Ray( cur, cur + rnd )
						.WithoutTags( "player", "ragdoll", "corpse", "pickup", "weapon", "localweapon", "effect", "trigger", "lootprop" )
						.Run();
					cur = tr.Hit ? (tr.HitPosition - tr.Normal * 16f) : tr.EndPosition;
					if ( TrySampleFloorPoint( scene, cur + Vector3.Up * 16f, 1024f, out floorPos ) )
					{
						cur = floorPos + Vector3.Up * 24f;
						gotFloor = true;
					}
				}
			}
			else
			{
				var fallback = CollectCandidateFloorPoints( scene, out _, out _ );
				if ( fallback.Count > 0 )
				{
					floorPos = fallback[Game.Random.Int( 0, fallback.Count - 1 )];
					gotFloor = true;
				}
			}

			if ( !gotFloor || IsVisibleToAnyPlayer( floorPos ) ) continue;
			int catIdx = PickCatalogIndex();
			var def = ZLootPropCatalog.GetByIndex( catIdx );
			if ( !TryValidateLootPropPlacement( scene, floorPos, def, placed, doorCenters, emptySpawns ) ) continue;

			SpawnLootPropEntity( scene, catIdx, floorPos, Game.Random.Float( 0f, 360f ) );
			return true;
		}
		return false;
	}

	public static ZLootProp SpawnLootPropEntity( Scene scene, int catalogIdx, Vector3 floorPos, float yaw )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return null;
		var def = ZLootPropCatalog.GetByIndex( catalogIdx );
		var sz = def.BoundsSize;
		float halfH = sz.z * 0.5f;

		var go = new GameObject( true, $"ZLootProp_{def.ShortName}" );
		go.Tags.Add( "solid" );
		go.Tags.Add( "prop" );
		go.Tags.Add( "lootprop" );
		go.WorldPosition = floorPos + Vector3.Up * (halfH + 0.5f);
		go.WorldRotation = Rotation.FromYaw( yaw );

		var box = go.AddComponent<BoxCollider>();
		box.Center = Vector3.Zero;
		box.Scale = sz;

		var rb = go.AddComponent<Rigidbody>();
		rb.MassOverride = def.Mass;
		rb.LinearDamping = 0.25f;
		rb.AngularDamping = 0.5f;

		var prop = go.AddComponent<ZLootProp>();
		prop.CatalogIndex = catalogIdx;
		prop.LootSize = def.Size;
		prop.LootCategory = def.Category;
		prop.SkinIndex = def.SkinCount > 1 ? Game.Random.Int( 0, def.SkinCount - 1 ) : 0;
		prop.IsMapProp = false;
		prop.PropMaterialKind = (int)def.MaterialKind;
		prop.PropMaxHealth = def.MaxHealth;

		go.NetworkSpawn( true, null );
		return prop;
	}

	public static void ClearAndSpawn( Scene scene, ZGameModeId mode, ZHomicideSubMode sub )
	{
		if ( !Networking.IsHost || !scene.IsValid() ) return;
		foreach ( var old in scene.GetAllComponents<ZWorldPickup>().ToArray() )
		{
			old.GameObject.Enabled = false;
			old.GameObject.Destroy();
		}

		// Spawn 30 clustered GitHub loot props for container modes and skip flooding loose ground pickups
		SpawnInitialLootProps( scene, mode, sub );
		if ( ZLootTables.ModeHasLootProps( mode, sub ) )
			return;

		// Exact GitHub MODE.LootSpawn: loose ground pickups strictly for Superfighters (noBoxes = true)
		if ( !ZLootTables.ModeHasMapLoot( mode, sub ) )
			return;

		var points = scene.GetAllComponents<ZSpawnPoint>()
			.Where( s => s.IsValid() && s.Active && s.Kind is ZSpawnKind.LootAny or ZSpawnKind.LootWeapon or ZSpawnKind.LootMed or ZSpawnKind.LootArmor or ZSpawnKind.LootFood )
			.OrderBy( _ => Game.Random.Float() )
			.ToList();
		if ( points.Count == 0 ) return;

		int activePlayers = Math.Max( 1, ZPlayerData.All().Count( p => !p.IsSpectator ) );
		int targetCap = mode switch
		{
			ZGameModeId.Superfighters => 5,
			ZGameModeId.Homicide when sub == ZHomicideSubMode.StateOfEmergency => Math.Clamp( 5 + activePlayers / 2, 6, 9 ),
			ZGameModeId.Homicide => Math.Clamp( 4 + activePlayers / 2, 5, 7 ),
			ZGameModeId.Defense => Math.Clamp( 5 + activePlayers / 2, 6, 8 ),
			ZGameModeId.Pathowogen => Math.Clamp( 5 + activePlayers / 2, 6, 8 ),
			_ => 6
		};

		int spawned = 0;
		for ( int i = 0; i < points.Count && spawned < targetCap; i++ )
		{
			var pt = points[i];
			var (kind, id, amount) = ZLootTables.RollLoot( pt.Kind, mode, sub );
			if ( string.IsNullOrEmpty( kind ) || string.IsNullOrEmpty( id ) ) continue;
			if ( SpawnRolledItem( scene, kind, id, amount, pt.WorldPosition + Vector3.Up * 8f, mode, sub ) )
				spawned++;
		}
	}

	public static bool SpawnRolledItem( Scene scene, string kind, string id, int amount, Vector3 pos, ZGameModeId mode, ZHomicideSubMode sub )
	{
		if ( !Networking.IsHost || !scene.IsValid() || string.IsNullOrEmpty( kind ) || string.IsNullOrEmpty( id ) )
			return false;

		if ( kind == "weapon" )
		{
			var wi = ZWeaponItem.Create( id, loaded: true );
			if ( wi is null ) return false;
			ZWorldPickup.SpawnWeapon( scene, wi, pos, Vector3.Zero );
			// Only rare companion ammo (20%) for Homicide SOE guns since SOE table has no *ammo* roll;
			// Defense/SFD/Pathowogen/Coop already roll *ammo* directly from their GitHub loot tables.
			if ( mode == ZGameModeId.Homicide && sub == ZHomicideSubMode.StateOfEmergency )
			{
				var def = ZWeaponDatabase.Get( id );
				if ( def is { IsFirearm: true }
					&& !string.IsNullOrEmpty( def.AmmoType )
					&& !string.Equals( def.AmmoType, "none", StringComparison.OrdinalIgnoreCase )
					&& Game.Random.Float() < 0.22f )
				{
					int ammoCount = ComputeCompanionAmmoCount( def );
					var offset = new Vector3( 14f, 0f, 2f );
					var wallTr = scene.Trace.Ray( pos, pos + offset )
						.WithoutTags( "player", "trigger", "effect", "pickup" ).Run();
					var ammoPos = wallTr.Hit ? (wallTr.HitPosition - offset.Normal * 6f) : (pos + offset);
					ZWorldPickup.SpawnAmmo( scene, def.AmmoType, ammoCount, ammoPos, Vector3.Zero );
				}
			}
			return true;
		}
		if ( kind == "armor" )
			return ZWorldPickup.SpawnArmor( scene, id, 0f, pos, Vector3.Zero ) is not null;
		if ( kind == "ammo" )
			return ZWorldPickup.SpawnAmmo( scene, id, Math.Max( amount, 8 ), pos, Vector3.Zero ) is not null;
		return false;
	}

	private static int ComputeCompanionAmmoCount( ZWeaponDef def )
	{
		var ammo = ZAmmoDatabase.Get( def.AmmoType );
		if ( def.Category == ZWeaponCategory.Launcher
			|| (ammo?.IsExplosive ?? false)
			|| def.AmmoType.Contains( "rpg", StringComparison.OrdinalIgnoreCase )
			|| def.AmmoType.Contains( "rocket", StringComparison.OrdinalIgnoreCase ) )
			return 1;
		if ( def.Category == ZWeaponCategory.Shotgun || (ammo?.IsBuckshot ?? false) )
			return Game.Random.Int( 6, 8 );
		if ( def.Category is ZWeaponCategory.Sniper or ZWeaponCategory.Revolver || def.BoltAction )
			return Game.Random.Int( 5, 8 );
		return Math.Clamp( def.ClipSize, 8, 24 );
	}
}
