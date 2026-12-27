namespace ZCity;

/// <summary>
/// Interactive hinged Z-City door: normal/stealth(Alt+E)/fast(Shift+E) open/close, double-door sync,
/// independent map-lock/nails/duct-tape/wedge barricades, kick/ram/shotgun/blast destruction.
/// All audio and breach VFX are broadcast via [Rpc.Broadcast] for full multiplayer parity.
/// </summary>
public sealed partial class ZDoor : Component
{
	public static readonly HashSet<ZDoor> All = new();

	private const int SndOpen = 0;
	private const int SndClose = 1;
	private const int SndLocked = 2;
	private const int SndUnlocked = 3;
	private const int SndJamWedge = 4;
	private const int SndDuctTape = 5;
	private const int SndNail = 6;
	private const int SndKick = 7;
	private const int SndKickOpen = 8;
	private const int SndBlast = 9;
	private const int SndJamChip = 10;
	private const int SndNailPull = 11;
	private const int SndTapeTear = 12;

	private static int _preloadedGen = -1;

	private static readonly string[] WoodKickSounds =
	[
		"physics/wood/wood_crate_impact_hard1.wav",
		"physics/wood/wood_crate_impact_hard2.wav",
		"physics/wood/wood_crate_impact_hard3.wav",
		"physics/wood/wood_crate_impact_hard4.wav"
	];

	private static readonly string[] MetalKickSounds =
	[
		"physics/metal/metal_box_impact_hard1.wav",
		"physics/metal/metal_box_impact_hard2.wav",
		"physics/metal/metal_box_impact_hard3.wav"
	];

	private static readonly string[] WoodCrateBreakSounds =
	[
		"physics/wood/wood_crate_break1.wav",
		"physics/wood/wood_crate_break2.wav",
		"physics/wood/wood_crate_break3.wav",
		"physics/wood/wood_crate_break4.wav",
		"physics/wood/wood_crate_break5.wav"
	];

	private static readonly string[] WoodFurnitureBreakSounds =
	[
		"physics/wood/wood_furniture_break1.wav",
		"physics/wood/wood_furniture_break2.wav"
	];

	private static readonly string[] MetalBreakSounds =
	[
		"physics/metal/metal_box_break1.wav",
		"physics/metal/metal_box_break2.wav"
	];

	private static readonly string[] WoodPlankSoftSounds =
	[
		"physics/wood/wood_plank_impact_soft1.wav",
		"physics/wood/wood_plank_impact_soft2.wav",
		"physics/wood/wood_plank_impact_soft3.wav"
	];

	private static readonly string[] WoodPlankHardSounds =
	[
		"physics/wood/wood_plank_impact_hard1.wav",
		"physics/wood/wood_plank_impact_hard2.wav",
		"physics/wood/wood_plank_impact_hard3.wav",
		"physics/wood/wood_plank_impact_hard4.wav",
		"physics/wood/wood_plank_impact_hard5.wav"
	];

	private static readonly string[] FleshSoftSounds =
	[
		"physics/body/body_medium_impact_soft1.wav",
		"physics/body/body_medium_impact_soft2.wav",
		"physics/body/body_medium_impact_soft3.wav",
		"physics/body/body_medium_impact_soft4.wav",
		"physics/body/body_medium_impact_soft5.wav",
		"physics/body/body_medium_impact_soft6.wav",
		"physics/body/body_medium_impact_soft7.wav"
	];

	[Property] public bool IsMetal { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool IsLocked { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool IsJammed { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsMapLocked { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsNailed { get; set; }
	[Sync( SyncFlags.FromHost )] public float TapeHealth { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HasWedge { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HasExternalWedge { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool IsOpen { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool IsBroken { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; } = 200f;
	[Sync( SyncFlags.FromHost )] public int NailCount { get; set; }
	[Sync( SyncFlags.FromHost )] private float _openDir { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] private float _targetAngle { get; set; }
	[Sync( SyncFlags.FromHost )] private float _swingSpeed { get; set; } = 7f;
	[Sync( SyncFlags.FromHost )] private float _wedgeSide { get; set; }
	[Property] public float OpenAngle { get; set; } = 95f;

	private Rotation _closedRot;
	private bool _hasClosedRot;
	private bool _initialMapLocked;
	private float _initialHealth = 200f;
	private float _currentAngle;
	private float _nextChipSnd;
	private bool _appliedBrokenVisual;
	private bool _lastWedgeVisualState;
	private GameObject _brokenClone;
	private GameObject _wedgeVisual;
	private BoxCollider _cachedBox;
	private ModelRenderer _cachedMr;
	private bool _boundsComponentsCached;

	protected override void OnAwake()
	{
		All.Add( this );
		EnsureClosedRot();
		if ( IsLocked && !IsJammed ) IsMapLocked = true;
	}

	protected override void OnEnabled()
	{
		All.Add( this );
	}

	protected override void OnDestroy()
	{
		All.Remove( this );
	}

	protected override void OnStart()
	{
		EnsureDoorSoundsPreloaded();
		ApplyBrokenStateVisual( IsBroken );
		SyncWedgeVisual();
	}

	private static void EnsureDoorSoundsPreloaded()
	{
		if ( Application.IsDedicatedServer || !ZGModContent.IsInitialized ) return;
		int gen = ZGModContent.IndexGeneration;
		if ( gen <= 0 || _preloadedGen == gen ) return;
		_preloadedGen = gen;

		PreloadDual( "doors/door_metal_medium_open1.wav" );
		PreloadDual( "doors/door_metal_medium_close1.wav" );
		PreloadDual( "doors/door1_move.wav" );
		PreloadDual( "doors/wood_stop1.wav" );
		PreloadDual( "doors/latchlocked2.wav" );
		PreloadDual( "doors/latchunlocked1.wav" );
		PreloadDual( "physics/wood/wood_box_impact_hard3.wav" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_ducttape.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/snd_jack_hmcd_hammerhit.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/nail_pull.mp3.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/tapetear.mp3.vsnd" );
		foreach ( var s in WoodKickSounds ) PreloadDual( s );
		foreach ( var s in MetalKickSounds ) PreloadDual( s );
		foreach ( var s in WoodCrateBreakSounds ) PreloadDual( s );
		foreach ( var s in WoodFurnitureBreakSounds ) PreloadDual( s );
		foreach ( var s in MetalBreakSounds ) PreloadDual( s );
		foreach ( var s in WoodPlankSoftSounds ) PreloadDual( s );
		foreach ( var s in WoodPlankHardSounds ) PreloadDual( s );
		foreach ( var s in FleshSoftSounds ) PreloadDual( s );
	}

	private static void PreloadDual( string relPath )
	{
		ZGModContent.PreloadSound( $"mount://hl2/sound/{relPath}.vsnd" );
		ZGModContent.PreloadSound( $"mount://gmod/sound/{relPath}.vsnd" );
	}

	private static bool TryPlaySourceSound( string relPath, Vector3 pos, float vol, float pitch, float dist = 1600f )
	{
		return ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{relPath}.vsnd", pos, vol, pitch, dist )
			|| ZGModContent.TryPlayMountedSound( $"mount://hl2/sound/{relPath}.vsnd", pos, vol, pitch, dist );
	}

	private static bool TryPlayRandomSourceSound( string[] relPaths, Vector3 pos, float vol, float pitch, float dist = 1600f )
	{
		if ( relPaths is null || relPaths.Length == 0 ) return false;
		return TryPlaySourceSound( Game.Random.FromArray( relPaths ), pos, vol, pitch, dist );
	}

	[Rpc.Broadcast]
	private void PlayDoorSoundRpc( int kind, Vector3 pos, bool isMetal )
	{
		if ( Application.IsDedicatedServer ) return;
		EnsureDoorSoundsPreloaded();

		switch ( kind )
		{
			case SndOpen:
				if ( isMetal )
				{
					if ( !TryPlaySourceSound( "doors/door_metal_medium_open1.wav", pos, 0.78f, Game.Random.Float( 0.95f, 1.05f ) ) )
						ZMath.PlaySound3D( ZSounds.DoorOpen, pos, 0.75f, 0.85f );
				}
				else
				{
					if ( !TryPlaySourceSound( "doors/door1_move.wav", pos, 0.75f, Game.Random.Float( 0.95f, 1.05f ) ) )
						ZMath.PlaySound3D( ZSounds.DoorOpen, pos, 0.75f );
				}
				break;

			case SndClose:
				if ( isMetal )
				{
					if ( !TryPlaySourceSound( "doors/door_metal_medium_close1.wav", pos, 0.78f, Game.Random.Float( 0.95f, 1.05f ) ) )
						ZMath.PlaySound3D( ZSounds.DoorClose, pos, 0.75f, 0.85f );
				}
				else
				{
					if ( !TryPlaySourceSound( "doors/wood_stop1.wav", pos, 0.75f, Game.Random.Float( 0.95f, 1.05f ) ) )
						ZMath.PlaySound3D( ZSounds.DoorClose, pos, 0.75f );
				}
				break;

			case SndLocked:
				if ( !TryPlaySourceSound( "doors/latchlocked2.wav", pos, 0.80f, Game.Random.Float( 0.95f, 1.05f ) ) )
					ZMath.PlaySound3D( ZSounds.DoorLock, pos, 0.80f );
				break;

			case SndUnlocked:
				if ( !TryPlaySourceSound( "doors/latchunlocked1.wav", pos, 0.80f, Game.Random.Float( 0.96f, 1.06f ) ) )
					ZMath.PlaySound3D( ZSounds.DoorLock, pos, 0.80f, 1.12f );
				break;

			case SndJamWedge:
				{
					bool played = TryPlayRandomSourceSound( WoodPlankSoftSounds, pos, 0.78f, Game.Random.Float( 0.95f, 1.08f ) );
					TryPlayRandomSourceSound( FleshSoftSounds, pos, 0.65f, Game.Random.Float( 0.92f, 1.06f ) );
					if ( !played )
						ZMath.PlaySound3D( ZSounds.DoorLock, pos, 0.80f );
				}
				break;

			case SndDuctTape:
				if ( !ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_hmcd_ducttape.wav.vsnd", pos, 0.72f, Game.Random.Float( 0.80f, 1.20f ), 1200f ) )
					ZMath.PlaySound3D( ZSounds.DoorLock, pos, 0.75f );
				break;

			case SndNail:
				if ( !ZGModContent.TryPlayMountedSound( "mount://gmod/sound/snd_jack_hmcd_hammerhit.wav.vsnd", pos, 0.85f, Game.Random.Float( 0.90f, 1.12f ), 1400f ) )
					ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, 0.85f, Game.Random.Float( 0.90f, 1.15f ) );
				break;

			case SndNailPull:
				if ( !ZGModContent.TryPlayMountedSound( "mount://gmod/sound/nail_pull.mp3.vsnd", pos, 0.80f, Game.Random.Float( 0.94f, 1.08f ), 1200f ) )
					ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, 0.70f, 1.2f );
				break;

			case SndTapeTear:
				if ( !ZGModContent.TryPlayMountedSound( "mount://gmod/sound/tapetear.mp3.vsnd", pos, 0.75f, Game.Random.Float( 0.92f, 1.10f ), 1200f ) )
					ZMath.PlaySound3D( ZSounds.Zipper, pos, 0.65f, 1.1f );
				break;

			case SndKick:
				if ( isMetal )
				{
					if ( !TryPlayRandomSourceSound( MetalKickSounds, pos, 0.95f, Game.Random.Float( 0.92f, 1.08f ), 1800f ) )
						ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, 0.95f, 0.85f );
				}
				else
				{
					if ( !TryPlayRandomSourceSound( WoodKickSounds, pos, 0.95f, Game.Random.Float( 0.92f, 1.08f ), 1800f ) )
						ZMath.PlaySound3D( ZSounds.ImpactWood, pos, 0.95f, 0.85f );
				}
				break;

			case SndKickOpen:
				if ( isMetal )
				{
					if ( !TryPlayRandomSourceSound( MetalKickSounds, pos, 0.95f, Game.Random.Float( 0.92f, 1.05f ), 1800f ) )
						ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, 0.95f, 0.88f );
					TryPlaySourceSound( "doors/door_metal_medium_open1.wav", pos, 0.72f, 1.08f );
				}
				else
				{
					bool slam = TryPlaySourceSound( "physics/wood/wood_box_impact_hard3.wav", pos, 0.95f, Game.Random.Float( 0.94f, 1.06f ), 1800f )
						|| TryPlayRandomSourceSound( WoodKickSounds, pos, 0.95f, Game.Random.Float( 0.92f, 1.08f ), 1800f );
					if ( !slam )
						ZMath.PlaySound3D( ZSounds.ImpactWood, pos, 0.95f, 0.88f );
					TryPlaySourceSound( "doors/door1_move.wav", pos, 0.68f, 1.12f );
				}
				break;

			case SndBlast:
				// Exact sv_util.lua:805-808 hgBlastThatDoor break layering (never horror knock.mp3!)
				if ( isMetal )
				{
					bool brk = TryPlayRandomSourceSound( MetalBreakSounds, pos, 1.0f, Game.Random.Float( 0.85f, 0.98f ), 2200f );
					bool imp = TryPlayRandomSourceSound( MetalKickSounds, pos, 0.92f, Game.Random.Float( 0.80f, 0.92f ), 2200f );
					if ( !brk && !imp )
						ZMath.PlaySound3D( ZSounds.ImpactMetal, pos, 1.0f, 0.78f );
				}
				else
				{
					bool crate = TryPlayRandomSourceSound( WoodCrateBreakSounds, pos, 0.95f, Game.Random.Float( 0.94f, 1.06f ), 2200f );
					bool furn = TryPlayRandomSourceSound( WoodFurnitureBreakSounds, pos, 0.95f, Game.Random.Float( 0.94f, 1.06f ), 2200f );
					if ( !crate && !furn )
						ZMath.PlaySound3D( ZSounds.ImpactWood, pos, 1.0f, 0.80f );
				}
				break;

			case SndJamChip:
				if ( !TryPlayRandomSourceSound( WoodPlankHardSounds, pos, 0.78f, Game.Random.Float( 0.90f, 1.12f ), 1500f ) )
					ZMath.PlaySound3D( ZSounds.ImpactWood, pos, 0.75f );
				break;
		}
	}

	[Rpc.Broadcast]
	private void PlayBlastFxRpc( Vector3 center, Vector3 launch, bool isMetal )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var dir = launch.LengthSquared > 0.001f ? launch.Normal : Vector3.Forward;
		ZBloodSystem.SpawnPrefabFx( Scene, isMetal ? ZModels.FxHitMetal : ZModels.FxHitWood, center, Rotation.LookAt( dir ), 1.4f, 1.1f );
	}

	private void EnsureClosedRot()
	{
		if ( _hasClosedRot ) return;
		_closedRot = WorldRotation;
		_initialHealth = Health > 0f ? Health : 200f;
		_initialMapLocked = IsLocked && !IsJammed;
		_hasClosedRot = true;
	}

	private void SyncLockState()
	{
		IsJammed = IsNailed || TapeHealth > 0f || HasWedge || HasExternalWedge;
		IsLocked = IsMapLocked || IsJammed;
	}

	private void ApplyBrokenStateVisual( bool broken )
	{
		_appliedBrokenVisual = broken;
		foreach ( var mr in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( !mr.IsValid() || mr.GameObject == _wedgeVisual ) continue;
			mr.Enabled = !broken;
		}
		foreach ( var col in GetComponentsInChildren<Collider>( true ) )
		{
			if ( !col.IsValid() || col.GameObject == _wedgeVisual ) continue;
			col.Enabled = !broken;
		}
		if ( broken && _wedgeVisual.IsValid() )
		{
			_wedgeVisual.Destroy();
			_wedgeVisual = null;
		}
	}

	[Rpc.Broadcast]
	private void BroadcastBrokenVisualRpc( bool broken ) => ApplyBrokenStateVisual( broken );

	/// <summary>Returns the world-space geometric center of the door leaf (instead of the hinge origin).</summary>
	public Vector3 GetDoorCenter()
	{
		if ( !_boundsComponentsCached )
		{
			_boundsComponentsCached = true;
			_cachedBox = GetComponent<BoxCollider>();
			_cachedMr = GetComponentInChildren<ModelRenderer>();
		}
		if ( _cachedBox.IsValid() ) return WorldTransform.PointToWorld( _cachedBox.Center );
		if ( _cachedMr.IsValid() && _cachedMr.Model is not null ) return _cachedMr.WorldTransform.PointToWorld( _cachedMr.Model.Bounds.Center );
		return WorldPosition + Vector3.Up * 48f;
	}

	private ZDoor FindSiblingDoor( float maxDist = 72f )
	{
		if ( !Scene.IsValid() ) return null;
		var myCenter = GetDoorCenter();
		ZDoor best = null;
		float bestSq = maxDist * maxDist;
		foreach ( var other in All )
		{
			if ( !other.IsValid() || other == this || other.Scene != Scene || !other.Active || other.IsBroken ) continue;
			float dSq = other.GetDoorCenter().DistanceSquared( myCenter );
			if ( dSq < bestSq )
			{
				bestSq = dSq;
				best = other;
			}
		}
		return best;
	}

	private void SyncWedgeVisual()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !HasWedge || HasExternalWedge || IsBroken )
		{
			if ( _wedgeVisual.IsValid() ) _wedgeVisual.Destroy();
			_wedgeVisual = null;
			return;
		}
		if ( _wedgeVisual.IsValid() ) return;
		EnsureClosedRot();
		var center = GetDoorCenter();
		float side = _wedgeSide >= 0f ? 1f : -1f;
		var go = new GameObject( true, "ZDoorWedgeVisual" ) { NetworkMode = NetworkMode.Never };
		go.Parent = GameObject;
		go.Tags.Add( "effect" );
		go.WorldPosition = new Vector3( center.x, center.y, WorldPosition.z + 2f ) + _closedRot.Forward * (side * 6f);
		go.WorldRotation = _closedRot * Rotation.FromYaw( side >= 0f ? 180f : 0f );
		go.WorldScale = 0.4f;
		var mr = go.AddComponent<ModelRenderer>();
		mr.RenderType = ModelRenderer.ShadowRenderType.Off;
		var mp = ZGModContent.ResolvePath( "mount://gmod/models/props_junk/wood_pallet001a_chunka1.mdl.vmdl" );
		var mdl = ZGModContent.GetModelOrFallback( mp, ZModels.Box, loaded =>
		{
			if ( mr.IsValid() && loaded is not null )
			{
				mr.Model = loaded;
				mr.Tint = Color.White;
				go.WorldScale = 0.4f;
			}
		}, out bool isMounted ) ?? Model.Load( ZModels.Box );
		mr.Model = mdl;
		if ( !isMounted )
		{
			mr.Tint = new Color( 0.48f, 0.34f, 0.20f );
			go.WorldScale = new Vector3( 0.14f, 0.08f, 0.06f );
		}
		_wedgeVisual = go;
	}


	protected override void OnUpdate()
	{
		if ( _appliedBrokenVisual != IsBroken )
			ApplyBrokenStateVisual( IsBroken );
		bool wantWedgeVis = HasWedge && !HasExternalWedge && !IsBroken;
		if ( wantWedgeVis != _lastWedgeVisualState )
		{
			_lastWedgeVisualState = wantWedgeVis;
			SyncWedgeVisual();
		}
		if ( IsBroken ) return;
		float desiredMag = IsOpen ? (_targetAngle > 1f ? _targetAngle : OpenAngle) : 0f;
		float target = IsOpen ? desiredMag * _openDir : 0f;
		float diff = MathF.Abs( _currentAngle - target );
		if ( diff <= 0.02f ) return;
		if ( !_hasClosedRot ) EnsureClosedRot();
		float spd = Math.Clamp( _swingSpeed > 0.1f ? _swingSpeed : 7f, 2f, 40f );
		_currentAngle = diff <= 0.08f ? target : _currentAngle.LerpTo( target, Math.Clamp( Time.Delta * spd, 0f, 1f ) );
		WorldRotation = _closedRot * Rotation.FromYaw( _currentAngle );
	}
}

/// <summary>
/// Matches sv_util.lua:849-853 (COLLISION_GROUP_WEAPON after 5s): adds "effect" tag after 5s
/// so fallen broken doors stop blocking players in doorways while still resting on world geometry.
/// </summary>
public sealed class ZBrokenDoorDebris : Component
{
	private float _bornAt;
	private bool _passThroughApplied;

	protected override void OnStart() => _bornAt = Time.Now;

	protected override void OnUpdate()
	{
		if ( _passThroughApplied || Time.Now - _bornAt < 5f ) return;
		_passThroughApplied = true;
		GameObject.Tags.Add( "effect" );
		Enabled = false;
	}
}

public sealed partial class ZExplosiveProp : Component
{
	public static readonly HashSet<ZExplosiveProp> All = new();

	[Property] public float Health { get; set; } = 50f;
	[Property] public bool IsFireBarrel { get; set; } = true;
	[Property] public float BlastRadius { get; set; } = 320f;
	[Sync( SyncFlags.FromHost )] public bool IsExploded { get; set; }
	private float _initialHealth = 50f;
	private Transform _initialTransform;
	private bool _initialized;
	private bool _appliedExplodedVisual;

	protected override void OnAwake()
	{
		All.Add( this );
		if ( !_initialized )
		{
			_initialHealth = Health;
			_initialTransform = WorldTransform;
			_initialized = true;
			if ( IsFireBarrel && GetComponent<ZGasLeak>() is null )
				GameObject.AddComponent<ZGasLeak>();
		}
	}

	protected override void OnEnabled()
	{
		All.Add( this );
	}

	protected override void OnDestroy()
	{
		All.Remove( this );
	}

	protected override void OnStart()
	{
		ApplyExplodedStateVisual( IsExploded );
	}

	protected override void OnUpdate()
	{
		if ( _appliedExplodedVisual != IsExploded )
			ApplyExplodedStateVisual( IsExploded );
	}

	private void ApplyExplodedStateVisual( bool exploded )
	{
		_appliedExplodedVisual = exploded;
		foreach ( var mr in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( mr.IsValid() ) mr.Enabled = !exploded;
		}
		foreach ( var col in GetComponentsInChildren<Collider>( true ) )
		{
			if ( col.IsValid() ) col.Enabled = !exploded;
		}
		var leak = GetComponent<ZGasLeak>( true );
		if ( leak.IsValid() ) leak.Enabled = !exploded;
	}

	[Rpc.Broadcast]
	private void BroadcastExplodedVisualRpc( bool exploded, bool resetLeak )
	{
		if ( resetLeak && !Networking.IsHost && IsFireBarrel )
		{
			var oldLeak = GetComponent<ZGasLeak>( true );
			if ( oldLeak.IsValid() ) oldLeak.Destroy();
			GameObject.AddComponent<ZGasLeak>();
		}
		ApplyExplodedStateVisual( exploded );
	}

}

public sealed class ZSpawnPoint : Component
{
	[Property] public ZSpawnKind Kind { get; set; } = ZSpawnKind.Player;
	[Property] public string Label { get; set; } = "";
}
