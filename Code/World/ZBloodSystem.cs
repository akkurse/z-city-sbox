namespace ZCity;

/// <summary>
/// Manages pooled blood/gas decals, 24 Hz physical parabolic blood droplets (matching Z-City
/// cl_blood.lua: grav=-2400*dt, drag=0.25*dt, arterial pulse-modulated squirts, streaks,
/// quantized decal pooling, and blooddrip SFX), soft sprite gunsmoke &amp; blood mist clouds,
/// velocity-stretched bullet tracers &amp; ricochet sparks, gore bursts, physical meat chunks,
/// Huntsman glowing footprints, and flammable liquid leak trails (liquidystuff).
/// </summary>
public sealed partial class ZBloodSystem : GameObjectSystem<ZBloodSystem>
{
	// Core s&box surface VFX/decal prefabs (verified in core/prefabs/)
	public const string FxHitDirt = "prefabs/surface/dirt-bullet.prefab";
	public const string FxDecalDirt = "prefabs/surface/dirt-bullet-decal.prefab";
	public const string FxHitWater = "prefabs/effects/water/bullet.prefab";

	private struct BloodDrop
	{
		public Vector3 Pos;
		public Vector3 PrevPos;
		public Vector3 Vel;
		public float Born;
		public float Life;
		public float Size;
		public bool Arterial;
		public bool IsGas;
		public bool WorldOnly;
		public bool IsGoreBurst;
		public bool Sliding;
		public Vector3 SlideNormal;
		public float NextSlideDecal;
		public Particle Particle;
	}

	private struct BloodCloud
	{
		public Vector3 Pos;
		public Vector3 PrevPos;
		public Vector3 Vel;
		public float Born;
		public float Life;
		public float Size;
		public float Roll;
		public float RollSpeed;
		public bool InWater;
		public bool IsSmoke;
		public bool IsSplatter;
		public Particle Particle;
	}

	private struct BloodSquirtEmitter
	{
		public Vector3 Pos;
		public Vector3 Dir;
		public Vector3 Wobble;
		public int Remaining;
		public int Total;
		public bool Arterial;
		public SkinnedModelRenderer Target;
		public string BoneName;
		public Vector3 LocalPos;
		public Rotation LocalDirRot;
		public float DirLength;
		public bool HasTarget;
		public bool IsVomit;
		public float StepInterval;
		public float StepAccum;
	}

	private struct TracerBeam
	{
		public Vector3 Start;
		public Vector3 End;
		public Vector3 Dir;
		public float Speed;
		public float Born;
		public float Duration;
		public Particle Particle;
	}

	private struct BulletDropSpark
	{
		public Vector3 Pos;
		public Vector3 Vel;
		public Vector3 Spin;
		public float Born;
		public Particle Particle;
	}

	private struct GasNode
	{
		public Vector3 Pos;
		public bool Burning;
		public float BurnUntil;
		public GameObject Attacker;
	}

	private struct FootprintMark
	{
		public Vector3 Pos;
		public Vector3 Normal;
		public Vector3 Fwd;
		public Color Tint;
		public float CreatedAt;
		public float MaxLifetime;
		public Particle Particle;
	}

	private readonly Queue<(GameObject Go, float ExpireAt)> _decals = new();
	private readonly Queue<(GameObject Go, float ExpireAt)> _impactDecals = new();
	private readonly Queue<GameObject> _fx = new();
	private readonly Queue<GameObject> _chunks = new();
	private readonly List<BloodDrop> _drops = new( 128 );
	private readonly List<BloodCloud> _clouds = new( 96 );
	private readonly List<BloodSquirtEmitter> _squirts = new( 16 );
	private readonly List<TracerBeam> _tracers = new( 48 );
	private readonly List<BulletDropSpark> _bulletDrops = new( 24 );
	private readonly List<GasNode> _gasNodes = new( 256 );
	private readonly List<FootprintMark> _footprints = new( 200 );
	private readonly Dictionary<long, int> _decalCounts = new();
	private readonly Dictionary<long, int> _gasDecalCounts = new();

	// Instance-scoped GPU-batched native ParticleEffect emitters (zero DebugOverlay wireframes, zero static Scene leaks)
	private GameObject _vfxRoot;
	private ParticleEffect _dropFx;
	private ParticleEffect _goreDropFx;
	private ParticleEffect _gasDropFx;
	private ParticleEffect _smokeFx;
	private ParticleEffect _bloodCloudFx;
	private ParticleEffect _bloodSprayFx;
	private ParticleEffect _tracerFx;
	private ParticleEffect _sparkFx;
	private ParticleEffect _footprintFx;
	private ParticleSpriteRenderer _footprintRenderer;
	private bool _footprintGModTexApplied;

	// Instance-scoped softened-roughness DecalDefinitions (eliminates mirror-glossy R=0.0 reflections)
	private DecalDefinition[] _bloodDecalDefs;
	private DecalDefinition _gasDecalDef;
	private Texture _bloodRmoTex;
	private Texture _gasRmoTex;
	private bool _decalDefsBuilt;

	private float _bloodAccum;
	private float _gasTickAccum;
	private float _nextDripSfx;
	private float _nextDecalExpireSweep;
	private float _nextFootprintSweep;
	private bool _footprintsHadParticles;
	private int _waterCheckedMapRev = -1;
	private bool _mapHasWater;
	private float _footprintDrawDistSqr = FootprintDistStandSqr;

	private const int MaxDecals = 140;
	private const int MaxImpactDecals = 72;
	private const int MaxFx = 64;
	private const int MaxDrops = 128;
	private const int MaxClouds = 96;
	private const int MaxChunks = 24;
	private const int MaxTracers = 48;
	private const int MaxBulletDrops = 24;
	private const int MaxFootprints = 200;
	private const float BloodStep = 1f / 24f; // Exact hg_blood_fps = 24
	private const float SquirtStep = 0.01f; // Exact cl_input.lua:167-201 100 Hz bloodsquirt
	private const float FootprintDistStandSqr = 290f * 290f;
	private const float FootprintDistCrouchSqr = 800f * 800f;
	private const float DrawDistSqr = 1024f * 1024f;
	private const float WorldBoundSqr = 32768f * 32768f;

	public ZBloodSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 10, TickSystem, "ZBloodSystem.Tick" );
	}

	public override void Dispose()
	{
		ClearAll();

		if ( _vfxRoot.IsValid() )
			_vfxRoot.Destroy();
		_vfxRoot = null;
		_dropFx = null;
		_goreDropFx = null;
		_gasDropFx = null;
		_smokeFx = null;
		_bloodCloudFx = null;
		_bloodSprayFx = null;
		_tracerFx = null;
		_sparkFx = null;
		_footprintFx = null;
		_footprintRenderer = null;
		_footprintGModTexApplied = false;

		_bloodDecalDefs = null;
		_gasDecalDef = null;
		_decalDefsBuilt = false;

		_bloodRmoTex?.Dispose();
		_bloodRmoTex = null;
		_gasRmoTex?.Dispose();
		_gasRmoTex = null;

		base.Dispose();
	}

	private static bool IsFiniteVec( Vector3 v ) =>
		float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z );

	private static void PruneQueue( Queue<GameObject> q, int cap )
	{
		while ( q.Count > 0 && !q.Peek().IsValid() )
			q.Dequeue();
		while ( q.Count > cap )
		{
			var old = q.Dequeue();
			if ( old.IsValid() ) old.Destroy();
		}
	}

	private static void PruneTimedQueue( Queue<(GameObject Go, float ExpireAt)> q, int cap, float now )
	{
		while ( q.Count > 0 )
		{
			var head = q.Peek();
			if ( !head.Go.IsValid() ) { q.Dequeue(); continue; }
			if ( head.ExpireAt > 0f && now >= head.ExpireAt )
			{
				q.Dequeue();
				head.Go.Destroy();
				continue;
			}
			break;
		}
		while ( q.Count > cap )
		{
			var old = q.Dequeue();
			if ( old.Go.IsValid() ) old.Go.Destroy();
		}
	}

	private bool HasWaterVolumesInScene()
	{
		int rev = ZMapLoader.MapLoadRevision;
		if ( _waterCheckedMapRev == rev ) return _mapHasWater;
		_waterCheckedMapRev = rev;
		_mapHasWater = false;
		if ( !Scene.IsValid() ) return false;
		foreach ( var col in Scene.GetAllComponents<Collider>() )
		{
			if ( col.IsValid() && col.Active && col.Tags.Has( "water" ) )
			{
				_mapHasWater = true;
				break;
			}
		}
		return _mapHasWater;
	}

	private bool EnsureVfxEmitters()
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return false;

		if ( _vfxRoot.IsValid() && _vfxRoot.Scene == Scene
			&& _dropFx.IsValid() && _goreDropFx.IsValid() && _gasDropFx.IsValid()
			&& _smokeFx.IsValid() && _bloodCloudFx.IsValid() && _bloodSprayFx.IsValid()
			&& _tracerFx.IsValid() && _sparkFx.IsValid() && _footprintFx.IsValid() )
		{
			// Lazily upgrade Huntsman footprint sprite once GMod content mounts
			if ( !_footprintGModTexApplied && ZGModContent.IsGModMounted && _footprintRenderer.IsValid() )
			{
				_footprintGModTexApplied = true;
				string fpPath = ZGModContent.ResolvePath( ZGModAssets.FootprintTex );
				if ( !string.IsNullOrEmpty( fpPath ) )
				{
					var fpTex = Texture.Load( fpPath );
					if ( fpTex is not null )
						_footprintRenderer.Sprite = Sprite.FromTexture( fpTex );
				}
			}
			return true;
		}

		// Clean up any partial/stale root before recreating (e.g. after scene cleanup)
		if ( _vfxRoot.IsValid() )
			_vfxRoot.Destroy();

		// Detach stale particle references from previous emitter instance
		for ( int i = 0; i < _drops.Count; i++ ) { var d = _drops[i]; d.Particle = null; _drops[i] = d; }
		for ( int i = 0; i < _clouds.Count; i++ ) { var c = _clouds[i]; c.Particle = null; _clouds[i] = c; }
		for ( int i = 0; i < _tracers.Count; i++ ) { var t = _tracers[i]; t.Particle = null; _tracers[i] = t; }
		for ( int i = 0; i < _bulletDrops.Count; i++ ) { var b = _bulletDrops[i]; b.Particle = null; _bulletDrops[i] = b; }
		for ( int i = 0; i < _footprints.Count; i++ ) { var f = _footprints[i]; f.Particle = null; _footprints[i] = f; }

		_vfxRoot = new GameObject( true, "ZBloodVfxEmitters" ) { NetworkMode = NetworkMode.Never };
		_vfxRoot.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_vfxRoot.Tags.Add( "effect" );
		_vfxRoot.WorldPosition = Vector3.Zero;

		(_dropFx, _) = CreateEmitter(
			"Drops", "textures/particles/base_sprite.vtex", MaxDrops * 2,
			additive: false, lighting: true, sheetSequence: false, sheetSeqMax: 0,
			velocityStretch: true, stretchTime: 0.018f, stretchLimits: new Vector2( 1.2f, 9.0f ),
			depthFeather: 0f, camFadeNear: 2f, camFadeFar: 5f );

		(_goreDropFx, _) = CreateEmitter(
			"GoreDrops", "textures/particles/fluid/splatter.vtex", MaxDrops * 2,
			additive: false, lighting: true, sheetSequence: false, sheetSeqMax: 0,
			velocityStretch: false, stretchTime: 0f, stretchLimits: Vector2.Zero,
			depthFeather: 0f, camFadeNear: 2f, camFadeFar: 5f );

		(_gasDropFx, _) = CreateEmitter(
			"GasDrops", "textures/particles/base_sprite.vtex", MaxDrops * 2,
			additive: false, lighting: true, sheetSequence: false, sheetSeqMax: 0,
			velocityStretch: true, stretchTime: 0.04f, stretchLimits: new Vector2( 6f, 22f ),
			depthFeather: 0f, camFadeNear: 2f, camFadeFar: 5f );

		(_smokeFx, _) = CreateEmitter(
			"Gunsmoke", "textures/particles/smoke/smoke_static_a.vtex", MaxClouds * 2,
			additive: false, lighting: true, sheetSequence: true, sheetSeqMax: 5,
			velocityStretch: false, stretchTime: 0f, stretchLimits: Vector2.Zero,
			depthFeather: 6f, camFadeNear: 6f, camFadeFar: 14f );

		(_bloodCloudFx, _) = CreateEmitter(
			"BloodMist", "textures/particles/smoke/smoke_static_a.vtex", MaxClouds * 2,
			additive: false, lighting: true, sheetSequence: true, sheetSeqMax: 5,
			velocityStretch: false, stretchTime: 0f, stretchLimits: Vector2.Zero,
			depthFeather: 1.5f, camFadeNear: 3f, camFadeFar: 9f );

		(_bloodSprayFx, _) = CreateEmitter(
			"BloodSpray", "textures/particles/fluid/splatter.vtex", MaxClouds * 2,
			additive: false, lighting: true, sheetSequence: false, sheetSeqMax: 0,
			velocityStretch: false, stretchTime: 0f, stretchLimits: Vector2.Zero,
			depthFeather: 1.0f, camFadeNear: 3f, camFadeFar: 8f );

		(_tracerFx, _) = CreateEmitter(
			"Tracers", "textures/particles/base_sprite.vtex", MaxTracers * 2,
			additive: true, lighting: false, sheetSequence: false, sheetSeqMax: 0,
			velocityStretch: true, stretchTime: 0.012f, stretchLimits: new Vector2( 10f, 80f ),
			depthFeather: 0f, camFadeNear: 4f, camFadeFar: 10f );

		(_sparkFx, _) = CreateEmitter(
			"Sparks", "textures/particles/particle_glow_01.vtex", MaxBulletDrops * 2,
			additive: true, lighting: false, sheetSequence: false, sheetSeqMax: 0,
			velocityStretch: true, stretchTime: 0.025f, stretchLimits: new Vector2( 1.0f, 10f ),
			depthFeather: 0f, camFadeNear: 2f, camFadeFar: 6f );

		_footprintGModTexApplied = false;
		string initFpTex = "textures/particles/glow_simple_01.vtex";
		if ( ZGModContent.IsGModMounted )
		{
			string resolved = ZGModContent.ResolvePath( ZGModAssets.FootprintTex );
			if ( !string.IsNullOrEmpty( resolved ) )
			{
				initFpTex = resolved;
				_footprintGModTexApplied = true;
			}
		}
		(_footprintFx, _footprintRenderer) = CreateEmitter(
			"Footprints", initFpTex, MaxFootprints + 64,
			additive: true, lighting: false, sheetSequence: false, sheetSeqMax: 0,
			velocityStretch: false, stretchTime: 0f, stretchLimits: Vector2.Zero,
			depthFeather: 2f, camFadeNear: 0f, camFadeFar: 0f,
			alignment: ParticleSpriteRenderer.BillboardAlignment.Particle );

		return true;
	}

	private (ParticleEffect Fx, ParticleSpriteRenderer Renderer) CreateEmitter(
		string name, string texturePath, int maxParticles,
		bool additive, bool lighting, bool sheetSequence, int sheetSeqMax,
		bool velocityStretch, float stretchTime, Vector2 stretchLimits,
		float depthFeather, float camFadeNear, float camFadeFar,
		ParticleSpriteRenderer.BillboardAlignment alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera )
	{
		var go = new GameObject( false, name )
		{
			Parent = _vfxRoot,
			NetworkMode = NetworkMode.Never
		};
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.Tags.Add( "effect" );

		var fx = go.AddComponent<ParticleEffect>();
		fx.MaxParticles = maxParticles;
		fx.Lifetime = 9999f;
		// Tiny nonzero TimeScale keeps particle Age > 0 & bounds/sheets/Kill() sweeps alive
		// while contributing <0.001 HU/frame drift (positions are overwritten every frame by Render*).
		fx.TimeScale = 0.0001f;
		fx.LocalSpace = 0f;
		fx.StartVelocity = 0f;
		fx.Damping = 0f;
		fx.Force = false;
		fx.Collision = false;
		fx.ApplyColor = false;
		fx.ApplyAlpha = false;
		fx.ApplyShape = false;
		fx.ApplyRotation = false;
		fx.SheetSequence = sheetSequence;
		if ( sheetSequence )
		{
			fx.SequenceTime = 0.5f;
			fx.SequenceSpeed = 0f;
			if ( sheetSeqMax > 0 )
			{
				fx.SequenceId = new ParticleFloat
				{
					Type = ParticleFloat.ValueType.Range,
					Evaluation = ParticleFloat.EvaluationType.Seed,
					ConstantA = 0f,
					ConstantB = sheetSeqMax
				};
			}
		}

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.ParticleEffect = fx;
		var tex = Texture.Load( texturePath ) ?? Texture.White;
		renderer.Sprite = Sprite.FromTexture( tex );
		renderer.Scale = 1f;
		renderer.Additive = additive;
		renderer.Lighting = lighting;
		renderer.Shadows = false;
		renderer.Opaque = false;
		renderer.Alignment = alignment;
		renderer.DepthFeather = depthFeather;
		renderer.CameraFadeNear = camFadeNear;
		renderer.CameraFadeFar = camFadeFar;
		renderer.VelocityStretch = velocityStretch;
		renderer.StretchTime = stretchTime;
		renderer.StretchLengthLimits = stretchLimits;
		renderer.StretchFadeIn = 0f;

		go.Enabled = true;
		return (fx, renderer);
	}

	private void EnsureDecalDefinitions()
	{
		if ( _decalDefsBuilt ) return;
		_decalDefsBuilt = true;

		// Wet-gloss dark blood RMO (~0.27 roughness): subtle realistic wet sheen without white sun-mirror glare
		_bloodRmoTex = Texture.Create( 1, 1, ImageFormat.RGBA8888 )
			.WithData( new byte[] { 68, 0, 255, 255 } )
			.WithName( "zcity_blood_rmo" )
			.Finish();
		_gasRmoTex = Texture.Create( 1, 1, ImageFormat.RGBA8888 )
			.WithData( new byte[] { 78, 0, 255, 255 } )
			.WithName( "zcity_gas_rmo" )
			.Finish();

		var list = new List<DecalDefinition>( ZModels.BloodDecals.Length );
		foreach ( var path in ZModels.BloodDecals )
		{
			var src = ResourceLibrary.Get<DecalDefinition>( path );
			if ( src is null ) continue;
			if ( src.ColorTexture is not null && _bloodRmoTex is not null )
			{
				list.Add( new DecalDefinition
				{
					ColorTexture = src.ColorTexture,
					NormalTexture = src.NormalTexture,
					RoughMetalOcclusionTexture = _bloodRmoTex,
					// Drop HeightTexture/Parallax so fine outer spatter droplets are never height-culled
					HeightTexture = null,
					ParallaxStrength = 0f,
					CoverageAmount = 1f,
					Tint = src.Tint,
					BlendMode = src.BlendMode,
					ColorMix = 1f,
					Width = src.Width,
					Height = src.Height,
					FilterMode = src.FilterMode
				} );
			}
			else
			{
				list.Add( src );
			}
		}
		_bloodDecalDefs = list.ToArray();

		// Organic greyscale liquid splatter decal for gasoline trails (eliminates hard geometric coin circle.decal!)
		var gasSplatterTex = Texture.Load( "textures/particles/fluid/splatter.vtex" );
		var circleSrc = ResourceLibrary.Get<DecalDefinition>( "decals/circle.decal" );
		if ( gasSplatterTex is not null && _gasRmoTex is not null )
		{
			_gasDecalDef = new DecalDefinition
			{
				ColorTexture = gasSplatterTex,
				NormalTexture = null,
				RoughMetalOcclusionTexture = _gasRmoTex,
				HeightTexture = null,
				ParallaxStrength = 0f,
				CoverageAmount = 1f,
				Tint = Color.White,
				BlendMode = circleSrc?.BlendMode ?? default,
				ColorMix = 0.88f,
				Width = 32f,
				Height = 32f,
				FilterMode = circleSrc?.FilterMode ?? default
			};
		}
		else if ( circleSrc is not null && circleSrc.ColorTexture is not null && _gasRmoTex is not null )
		{
			_gasDecalDef = new DecalDefinition
			{
				ColorTexture = circleSrc.ColorTexture,
				NormalTexture = circleSrc.NormalTexture,
				RoughMetalOcclusionTexture = _gasRmoTex,
				HeightTexture = circleSrc.HeightTexture,
				ParallaxStrength = 0f,
				CoverageAmount = circleSrc.CoverageAmount,
				Tint = Color.White,
				BlendMode = circleSrc.BlendMode,
				ColorMix = 0.85f,
				Width = circleSrc.Width,
				Height = circleSrc.Height,
				FilterMode = circleSrc.FilterMode
			};
		}
		else
		{
			_gasDecalDef = circleSrc;
		}
	}

	private static bool IsLivingOrCorpseCollider( GameObject go )
	{
		if ( !go.IsValid() ) return false;
		if ( go.Tags.Has( "player" ) || go.Tags.Has( "ragdoll" ) || go.Tags.Has( "corpse" ) )
			return true;
		var root = go.Root;
		if ( root.IsValid() && root != go
			&& (root.Tags.Has( "player" ) || root.Tags.Has( "ragdoll" ) || root.Tags.Has( "corpse" )) )
			return true;
		return false;
	}

	private static bool ShouldParentTo( GameObject parent, Scene scene )
	{
		if ( !parent.IsValid() || !scene.IsValid() || parent.Scene != scene ) return false;
		if ( IsLivingOrCorpseCollider( parent ) ) return false;
		var s = parent.WorldScale;
		if ( !IsFiniteVec( s ) || s.LengthSquared < 0.001f ) return false;

		// Parent decals onto dynamic/movable entities (doors, explosive barrels, physics props, pickups)
		// while leaving static map brush geometry in world space.
		int depth = 0;
		for ( var cur = parent; cur.IsValid() && depth < 4; cur = cur.Parent, depth++ )
		{
			if ( cur.GetComponent<ZDoor>( true ) is not null
				|| cur.GetComponent<ZExplosiveProp>( true ) is not null
				|| cur.GetComponent<Rigidbody>( true ) is not null
				|| cur.GetComponent<ZWorldPickup>( true ) is not null )
				return true;
		}
		return false;
	}

	private static bool TryResolveBoneTransform( SkinnedModelRenderer target, string boneName, out Transform tx )
	{
		tx = Transform.Zero;
		if ( !target.IsValid() || !target.Active || string.IsNullOrEmpty( boneName ) ) return false;
		var bo = target.GetBoneObject( boneName );
		if ( bo.IsValid() )
		{
			var wt = bo.WorldTransform;
			if ( IsFiniteVec( wt.Position ) )
			{
				tx = wt;
				return true;
			}
		}
		if ( target.TryGetBoneTransform( boneName, out var bt ) && IsFiniteVec( bt.Position ) )
		{
			tx = bt;
			return true;
		}
		return false;
	}

	private void TickSystem()
	{
		if ( !Scene.IsValid() ) return;
		float dt = Math.Min( Time.Delta, 0.05f );

		if ( !Application.IsDedicatedServer )
		{
			// Exact cl_input.lua:167-201: tick bloodsquirts at 100 Hz (0.01s) independently of 24 Hz drop sim
			if ( _squirts.Count > 0 ) TickSquirts( dt );

			if ( _drops.Count > 0 || _clouds.Count > 0 )
			{
				_bloodAccum = Math.Min( _bloodAccum + dt, BloodStep * 4f );
				while ( _bloodAccum >= BloodStep )
				{
					_bloodAccum -= BloodStep;
					if ( _drops.Count > 0 ) StepDrops( BloodStep );
					if ( _clouds.Count > 0 ) StepClouds( BloodStep );
				}
				float interp = Math.Clamp( _bloodAccum / BloodStep, 0f, 1f );
				if ( _drops.Count > 0 ) RenderDrops( interp );
				if ( _clouds.Count > 0 ) RenderClouds( interp );
			}
			else
			{
				_bloodAccum = 0f;
			}

			if ( _tracers.Count > 0 ) TickAndRenderTracers();
			if ( _bulletDrops.Count > 0 ) TickAndRenderBulletDrops( dt );
			if ( _footprints.Count > 0 ) RenderFootprints( dt );

			// 1 Hz centralized decal lifetime sweep (eliminates 200+ per-decal ZAutoDestroy.OnUpdate() ticks/frame!)
			if ( (_decals.Count > 0 || _impactDecals.Count > 0) && Time.Now >= _nextDecalExpireSweep )
			{
				float now = Time.Now;
				_nextDecalExpireSweep = now + 1.0f;
				if ( _decals.Count > 0 ) PruneTimedQueue( _decals, MaxDecals, now );
				if ( _impactDecals.Count > 0 ) PruneTimedQueue( _impactDecals, MaxImpactDecals, now );
			}
		}

		if ( Networking.IsHost && _gasNodes.Count > 0 )
		{
			_gasTickAccum += dt;
			if ( _gasTickAccum >= 1f )
			{
				_gasTickAccum -= 1f;
				TickGasNodes();
			}
		}
	}

	private void KillDropAt( int index )
	{
		_drops[index].Particle?.Kill();
		_drops.RemoveAt( index );
	}

	private void KillCloudAt( int index )
	{
		_clouds[index].Particle?.Kill();
		_clouds.RemoveAt( index );
	}

	private void StepDrops( float dt )
	{
		float now = Time.Now;
		var cam = Scene.Camera;
		bool hasCam = cam.IsValid();
		var camPos = hasCam ? cam.WorldPosition : Vector3.Zero;

		for ( int i = _drops.Count - 1; i >= 0; i-- )
		{
			var d = _drops[i];
			if ( now - d.Born >= d.Life || !IsFiniteVec( d.Pos ) || d.Pos.LengthSquared > WorldBoundSqr )
			{
				KillDropAt( i );
				continue;
			}

			d.PrevPos = d.Pos;
			// Exact cl_blood.lua: drag = LerpVector(0.25 * dt, vel, 0); grav = -2400 * dt (gas: -40/tick)
			d.Vel *= MathF.Max( 0f, 1f - 0.25f * dt );
			d.Vel.z += d.IsGas ? -40f : (-2400f * dt);

			var next = d.Pos + d.Vel * dt;
			if ( d.Sliding )
			{
				// Exact cl_blood.lua:224-266 sliding entity surface drip with tangent-plane projection
				var tangent = Vector3.Down - d.SlideNormal * Vector3.Dot( Vector3.Down, d.SlideNormal );
				var slideDir = d.Vel * 0.35f + tangent * 24f;
				if ( slideDir.LengthSquared < 1f )
				{
					// Never leave unparented static world decals floating on players/ragdolls/corpses
					var worldCheck = Scene.Trace.Ray( d.Pos + d.SlideNormal * 2f, d.Pos - d.SlideNormal * 4f )
						.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup" ).Run();
					if ( worldCheck.Hit && !IsLivingOrCorpseCollider( worldCheck.GameObject ) )
						PlacePooledBloodDecal( worldCheck.HitPosition, worldCheck.Normal, d.Arterial, d.Size * 0.6f, worldCheck.GameObject );
					KillDropAt( i );
					continue;
				}
				d.Vel = slideDir.Normal * MathF.Max( d.Vel.Length * 0.85f, 4f );
				next = d.Pos + d.Vel * dt;
				var stick = Scene.Trace.Ray( next + d.SlideNormal * 3f, next - d.SlideNormal * 4f )
					.WithAnyTags( "player", "ragdoll", "solid" ).WithoutTags( "effect", "trigger", "pickup" ).Run();
				if ( stick.Hit )
				{
					d.Pos = stick.HitPosition + stick.Normal * 0.4f;
					d.SlideNormal = stick.Normal;
					if ( now >= d.NextSlideDecal )
					{
						d.NextSlideDecal = now + 1.0f;
						if ( !stick.HasTag( "player" ) && !stick.HasTag( "ragdoll" ) && !stick.HasTag( "corpse" ) && !IsLivingOrCorpseCollider( stick.GameObject ) )
							PlacePooledBloodDecal( stick.HitPosition, stick.Normal, d.Arterial, d.Size * 0.55f, stick.GameObject );
					}
					if ( d.Vel.LengthSquared < 1.5f ) { KillDropAt( i ); continue; }
					_drops[i] = d;
					continue;
				}
				d.Sliding = false;
			}

			// Probe water trigger volumes ONLY if the current map actually contains water volumes (halves blood raycasts on dry maps!)
			if ( !d.IsGas && HasWaterVolumesInScene() )
			{
				var waterTr = Scene.Trace.Ray( d.Pos, next )
					.WithTag( "water" )
					.HitTriggersOnly()
					.Run();
				if ( waterTr.Hit )
				{
					var wPos = waterTr.StartedSolid ? d.Pos : waterTr.HitPosition;
					SpawnBloodCloud( Scene, wPos, d.Vel / 20f + Vector3.Random, 26f, 10f, inWater: true );
					KillDropAt( i );
					continue;
				}
			}

			// Blood droplets ALWAYS ignore player/ragdoll/corpse colliders so sprays/drips spawned at
			// impact points or wounds never die on tick 1 inside the victim's own capsule/hitbox!
			bool traceWorldOnly = !d.IsGas || d.WorldOnly || (now - d.Born) < 0.10f;
			var tr = traceWorldOnly
				? Scene.Trace.Ray( d.Pos, next ).WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup" ).Run()
				: Scene.Trace.Ray( d.Pos, next ).WithoutTags( "effect", "trigger", "pickup" ).Run();

			if ( tr.Hit )
			{
				bool hitLivingOrCorpse = tr.HasTag( "player" ) || tr.HasTag( "ragdoll" ) || tr.HasTag( "corpse" ) || IsLivingOrCorpseCollider( tr.GameObject );
				if ( d.IsGas )
				{
					if ( !hitLivingOrCorpse )
						PlacePooledGasDecal( tr.HitPosition, tr.Normal, tr.GameObject );
					if ( now >= _nextDripSfx && Game.Random.Float() < 0.35f && (!hasCam || tr.HitPosition.DistanceSquared( camPos ) <= 650f * 650f) )
					{
						_nextDripSfx = now + 0.09f;
						ZGModContent.PlayRandomMountedSound( ZGModAssets.BloodDrips, tr.HitPosition, Game.Random.Float( 0.14f, 0.25f ), Game.Random.Float( 0.80f, 1.20f ), 900f );
					}
					KillDropAt( i );
				}
				else if ( tr.HasTag( "water" ) )
				{
					// Enters solid water brush -> expanding bloodparticles2 cloud (cl_blood.lua:188-193)
					SpawnBloodCloud( Scene, tr.HitPosition, d.Vel / 20f + Vector3.Random, 26f, 10f, inWater: true );
					KillDropAt( i );
				}
				else if ( hitLivingOrCorpse )
				{
					KillDropAt( i );
				}
				else
				{
					float decalScaleMul = d.IsGoreBurst ? Math.Clamp( d.Size * 0.2f, 0.95f, 1.5f ) : d.Size;
					PlacePooledBloodDecal( tr.HitPosition, tr.Normal, d.Arterial, decalScaleMul, tr.GameObject );
					if ( now >= _nextDripSfx && Game.Random.Float() < 0.35f && (!hasCam || tr.HitPosition.DistanceSquared( camPos ) <= 650f * 650f) )
					{
						_nextDripSfx = now + 0.09f;
						bool isMetal = tr.Surface?.ResourceName?.Contains( "metal", StringComparison.OrdinalIgnoreCase ) == true;
						ZGModContent.PlayRandomMountedSound( ZGModAssets.BloodDrips, tr.HitPosition, Game.Random.Float( 0.12f, 0.32f ), isMetal ? Game.Random.Float( 1.0f, 1.2f ) : Game.Random.Float( 0.8f, 1.2f ) );
						if ( isMetal )
							ZGModContent.TryPlayMountedSound( "mount://gmod/sound/zbattle/blood_drop_metal.mp3.vsnd", tr.HitPosition, Game.Random.Float( 0.12f, 0.30f ), Game.Random.Float( 1.0f, 1.2f ), 900f );
					}
					// Steep wall splatters occasionally run down the wall before dripping to the floor
					if ( !d.Sliding && MathF.Abs( tr.Normal.z ) < 0.55f && d.Vel.LengthSquared < 60000f && Game.Random.Float() < 0.30f )
					{
						d.Sliding = true;
						d.Pos = tr.HitPosition + tr.Normal * 0.4f;
						d.SlideNormal = tr.Normal;
						d.Vel = Vector3.Down * 18f;
						d.NextSlideDecal = now + 0.35f;
						_drops[i] = d;
					}
					else
					{
						KillDropAt( i );
					}
				}
				continue;
			}

			d.Pos = next;
			_drops[i] = d;
		}
	}

	private void RenderDrops( float interp )
	{
		if ( !EnsureVfxEmitters() ) return;
		var cam = Scene.Camera;
		bool hasCam = cam.IsValid();
		var camPos = hasCam ? cam.WorldPosition : Vector3.Zero;

		for ( int i = 0; i < _drops.Count; i++ )
		{
			var d = _drops[i];
			var pos = Vector3.Lerp( d.PrevPos, d.Pos, interp );
			bool visible = !hasCam || pos.DistanceSquared( camPos ) <= DrawDistSqr;

			var fx = d.IsGas ? _gasDropFx : (d.IsGoreBurst ? _goreDropFx : _dropFx);
			var p = d.Particle;
			if ( p is null )
			{
				if ( !visible ) continue;
				p = fx.Emit( pos, 0f );
				if ( p is null ) continue;
				d.Particle = p;
				_drops[i] = d;
			}

			p.Position = pos;
			// Non-zero velocity ensures VelocityStretch sprites never collapse to zero length
			p.Velocity = d.Vel.LengthSquared > 1f ? d.Vel : Vector3.Down * 40f;
			if ( d.IsGas )
			{
				// Exact cl_gasoline.lua:72 — visible ~6-10u wide amber gasoline stream Color(131,70,21,250)
				p.Size = new Vector3( Math.Clamp( d.Size, 6f, 10f ) );
				p.Color = new Color( 131f / 255f, 70f / 255f, 21f / 255f );
				p.Alpha = visible ? 0.92f : 0f;
			}
			else if ( d.IsGoreBurst )
			{
				// Realistic compact dark-maroon gore-burst splatters (splatter.vtex fills 91% of quad -> 1.8-3.4 HU)
				p.Size = new Vector3( Math.Clamp( d.Size * 0.36f, 1.8f, 3.4f ) );
				p.Color = new Color( 0.24f, 0.008f, 0.008f );
				p.Alpha = visible ? 0.94f : 0f;
			}
			else
			{
				// Realistic crisp dark-maroon blood droplets (~0.6-1.3 HU venous, ~0.8-1.6 HU arterial streaks; cl_blood.lua:71)
				float dropDiam = d.Arterial
					? Math.Clamp( d.Size * 0.85f, 0.75f, 1.60f )
					: Math.Clamp( d.Size * 0.65f, 0.55f, 1.30f );
				p.Size = new Vector3( dropDiam );
				p.Color = d.Arterial ? new Color( 0.40f, 0.012f, 0.011f ) : new Color( 0.22f, 0.007f, 0.007f );
				p.Alpha = visible ? 0.95f : 0f;
			}
		}
	}

	private void StepClouds( float dt )
	{
		float now = Time.Now;
		for ( int i = _clouds.Count - 1; i >= 0; i-- )
		{
			var c = _clouds[i];
			if ( now - c.Born >= c.Life || !IsFiniteVec( c.Pos ) )
			{
				KillCloudAt( i );
				continue;
			}
			c.PrevPos = c.Pos;
			c.Vel *= MathF.Max( 0f, 1f - (c.IsSplatter ? 3.4f : c.IsSmoke ? 1.35f : 0.55f) * dt );
			if ( c.IsSplatter ) c.Vel.z -= 180f * dt;
			else if ( c.IsSmoke ) c.Vel.z += 16f * dt;
			else if ( !c.InWater ) c.Vel.z -= 6f * dt;
			c.Pos += c.Vel * dt;
			c.Roll += c.RollSpeed * dt;
			_clouds[i] = c;
		}
	}

	private void RenderClouds( float interp )
	{
		if ( !EnsureVfxEmitters() ) return;
		var cam = Scene.Camera;
		bool hasCam = cam.IsValid();
		var camPos = hasCam ? cam.WorldPosition : Vector3.Zero;
		float now = Time.Now;

		for ( int i = 0; i < _clouds.Count; i++ )
		{
			var c = _clouds[i];
			var pos = Vector3.Lerp( c.PrevPos, c.Pos, interp );
			bool visible = !hasCam || pos.DistanceSquared( camPos ) <= DrawDistSqr;

			float life = MathF.Max( c.Life, 0.05f );
			float ageFrac = Math.Clamp( (now - c.Born) / life, 0f, 1f );
			float rem = 1f - ageFrac;
			// Blood mist & wet splatter puffs must be immediately visible on frame 0 (never Alpha=0 at spawn!)
			float fadeIn = c.IsSplatter
				? 1.0f
				: (c.IsSmoke
					? Math.Clamp( ageFrac / 0.12f, 0f, 1f )
					: MathX.Lerp( 0.65f, 1.0f, Math.Clamp( ageFrac / 0.06f, 0f, 1f ) ));
			float fadeOut = rem * rem;

			var fx = c.IsSplatter ? _bloodSprayFx : (c.IsSmoke ? _smokeFx : _bloodCloudFx);
			var p = c.Particle;
			if ( p is null )
			{
				if ( !visible ) continue;
				p = fx.Emit( pos, 0f );
				if ( p is null ) continue;
				c.Particle = p;
				_clouds[i] = c;
			}

			float szMul = c.IsSplatter
				? MathX.Lerp( 0.50f, 1.08f, ageFrac )
				: (c.IsSmoke
					? MathX.Lerp( 0.45f, 1.15f, ageFrac )
					: (c.InWater ? MathX.Lerp( 0.35f, 1.35f, ageFrac ) : MathX.Lerp( 0.50f, 1.05f, ageFrac )));
			float maxDiam = c.IsSplatter ? 10.5f : (c.IsSmoke ? 44f : (c.InWater ? 34f : 11.5f));
			float diameter = Math.Clamp( c.Size * szMul, 2.5f, maxDiam );

			p.Position = pos;
			p.Velocity = c.Vel;
			p.Angles = new Angles( 0f, 0f, c.Roll );
			p.Size = new Vector3( diameter );
			p.Color = c.IsSplatter
				? new Color( 0.28f, 0.009f, 0.009f )
				: (c.IsSmoke
					? new Color( 0.78f, 0.77f, 0.76f )
					: (c.InWater ? new Color( 0.16f, 0.006f, 0.006f ) : new Color( 0.18f, 0.006f, 0.006f )));
			float peakAlpha = c.IsSplatter ? 0.78f : (c.IsSmoke ? 0.18f : (c.InWater ? 0.52f : 0.26f));
			p.Alpha = visible ? (peakAlpha * fadeIn * fadeOut) : 0f;
		}
	}

	private void TickSquirts( float dt )
	{
		for ( int i = _squirts.Count - 1; i >= 0; i-- )
		{
			var s = _squirts[i];
			if ( s.Remaining <= 0 ) { _squirts.RemoveAt( i ); continue; }

			if ( s.HasTarget )
			{
				if ( !s.Target.IsValid() || !s.Target.Active )
				{
					_squirts.RemoveAt( i );
					continue;
				}
				if ( TryResolveBoneTransform( s.Target, s.BoneName, out var boneTx ) )
				{
					s.Pos = boneTx.PointToWorld( s.LocalPos );
					var worldDirRot = boneTx.Rotation * s.LocalDirRot;
					s.Dir = worldDirRot.Forward * s.DirLength;
				}
			}

			float step = MathF.Max( s.StepInterval, 0.005f );
			s.StepAccum = MathF.Min( s.StepAccum + dt, step * 6f );
			int emitted = 0;
			while ( s.StepAccum >= step && s.Remaining > 0 && emitted < 4 )
			{
				s.StepAccum -= step;
				emitted++;
				if ( s.IsVomit )
				{
					// Exact bloodsquirt2 (cl_input.lua:203-262)
					float amt = MathF.Max( (float)s.Remaining / Math.Max( s.Total, 1 ), 0.2f );
					if ( Game.Random.Int( 1, 5 ) != 1 )
					{
						var vel = s.Dir * (amt * 90f) + ZMath.VectorRand( -amt * 25f, amt * 25f );
						DripBlood( Scene, s.Pos, vel, arterial: false, size: Game.Random.Float( 0.9f, 1.4f ), randSpread: 0f );
					}
				}
				else
				{
					// Exact bloodsquirt (cl_input.lua:167-201) — zero extra DripBlood jitter
					float amt = (float)s.Remaining / Math.Max( s.Total, 1 );
					s.Wobble += ZMath.VectorRand( -amt * 5f, amt * 5f );
					var vel = s.Dir * (amt * 90f) + s.Wobble * amt;
					DripBlood( Scene, s.Pos, vel, s.Arterial, 1.5f, randSpread: 0f );
				}
				s.Remaining--;
			}

			if ( s.Remaining <= 0 ) { _squirts.RemoveAt( i ); continue; }
			_squirts[i] = s;
		}
	}

	private void TickAndRenderTracers()
	{
		if ( !EnsureVfxEmitters() ) return;
		float now = Time.Now;

		for ( int i = _tracers.Count - 1; i >= 0; i-- )
		{
			var t = _tracers[i];
			float u = (now - t.Born) / MathF.Max( t.Duration, 0.004f );
			if ( u >= 1f )
			{
				t.Particle?.Kill();
				_tracers.RemoveAt( i );
				continue;
			}

			var headPos = Vector3.Lerp( t.Start, t.End, Math.Clamp( u, 0f, 1f ) );
			var p = t.Particle;
			if ( p is null )
			{
				p = _tracerFx.Emit( headPos, 0f );
				if ( p is null ) continue;
				t.Particle = p;
				_tracers[i] = t;
			}

			var vel = t.Dir * t.Speed;
			p.Position = headPos;
			p.Velocity = vel;
			p.Size = new Vector3( 0.55f );
			p.Color = new Color( 1.9f, 1.45f, 0.78f );
			p.Alpha = Math.Clamp( 1f - u * 0.25f, 0.35f, 0.92f );
		}
	}

	private void TickAndRenderBulletDrops( float dt )
	{
		if ( !EnsureVfxEmitters() ) return;
		float now = Time.Now;

		for ( int i = _bulletDrops.Count - 1; i >= 0; i-- )
		{
			var b = _bulletDrops[i];
			float age = now - b.Born;
			if ( age >= 3f || !IsFiniteVec( b.Pos ) )
			{
				b.Particle?.Kill();
				_bulletDrops.RemoveAt( i );
				continue;
			}

			b.Vel += b.Spin * MathF.Min( dt * 60f, 1.5f );
			b.Spin *= MathF.Pow( 15f / 16f, dt * 60f );
			b.Vel *= MathF.Pow( 0.995f, dt * 60f );
			b.Vel.z -= 280f * dt;
			var next = b.Pos + b.Vel * dt;
			var tr = Scene.Trace.Ray( b.Pos, next ).WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" ).Run();
			if ( tr.Hit )
			{
				b.Pos = tr.HitPosition + tr.Normal * 0.5f;
				b.Vel = Vector3.Reflect( b.Vel, tr.Normal ) * 0.5f;
			}
			else
			{
				b.Pos = next;
			}

			float a = Math.Clamp( 1f - age / 3f, 0f, 1f );
			var p = b.Particle;
			if ( p is null )
			{
				p = _sparkFx.Emit( b.Pos, 0f );
				if ( p is not null ) b.Particle = p;
			}
			if ( p is not null )
			{
				p.Position = b.Pos;
				p.Velocity = b.Vel;
				p.Size = new Vector3( 0.9f * a + 0.35f );
				p.Color = new Color( 2.2f, 1.2f, 0.25f );
				p.Alpha = a * a;
			}

			_bulletDrops[i] = b;
		}
	}

	public static void SpawnBloodCloud( Scene scene, Vector3 pos, Vector3 vel, float size = 25f, float life = 1.0f, bool inWater = false, bool isSmoke = false, bool isSplatter = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) || !IsFiniteVec( vel ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;

		// Skip off-range clouds to keep emitter pool crisp near the player
		var cam = scene.Camera;
		if ( cam.IsValid() && pos.DistanceSquared( cam.WorldPosition ) > DrawDistSqr ) return;

		if ( sys._clouds.Count >= MaxClouds ) sys.KillCloudAt( 0 );
		sys._clouds.Add( new BloodCloud
		{
			Pos = pos,
			PrevPos = pos,
			Vel = vel,
			Born = Time.Now,
			Life = Math.Clamp( life, 0.12f, 15f ),
			Size = Math.Clamp( size, 2f, 40f ),
			Roll = Game.Random.Float( 0f, 360f ),
			RollSpeed = Game.Random.Float( -38f, 38f ),
			InWater = inWater,
			IsSmoke = isSmoke,
			IsSplatter = isSplatter
		} );
	}

	/// <summary>
	/// Starts a 100 Hz (0.01s) directional blood squirt (bloodsquirt) or blood vomit stream (bloodsquirt2),
	/// optionally tracking a live bone on a SkinnedModelRenderer so the squirt follows a collapsing body.
	/// </summary>
	public static void StartBloodSquirt(
		Scene scene, Vector3 pos, Vector3 dir, int ticks = 250, bool arterial = true,
		SkinnedModelRenderer target = null, string boneName = null, float tickInterval = SquirtStep, bool isVomit = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) || !IsFiniteVec( dir ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		if ( sys._squirts.Count >= 16 ) sys._squirts.RemoveAt( 0 );

		int clamped = Math.Clamp( ticks, 5, 250 );
		float interval = Math.Clamp( float.IsFinite( tickInterval ) ? tickInterval : SquirtStep, 0.005f, 0.25f );
		float dirLen = dir.Length;
		var safeDir = dirLen > 0.0001f ? (dir / dirLen) : Vector3.Forward;
		float effectiveLen = dirLen > 0.0001f ? dirLen : 1f;

		bool hasTarget = false;
		Vector3 localPos = Vector3.Zero;
		Rotation localDirRot = Rotation.Identity;
		if ( target.IsValid() && !string.IsNullOrEmpty( boneName ) && TryResolveBoneTransform( target, boneName, out var boneTx ) )
		{
			hasTarget = true;
			localPos = boneTx.PointToLocal( pos );
			var dirUp = MathF.Abs( safeDir.z ) > 0.95f ? Vector3.Forward : Vector3.Up;
			var worldDirRot = Rotation.LookAt( safeDir, dirUp );
			localDirRot = boneTx.Rotation.Inverse * worldDirRot;
		}

		sys._squirts.Add( new BloodSquirtEmitter
		{
			Pos = pos,
			Dir = dir,
			Wobble = Vector3.Zero,
			Remaining = clamped,
			Total = clamped,
			Arterial = isVomit ? false : arterial,
			Target = hasTarget ? target : null,
			BoneName = hasTarget ? boneName : null,
			LocalPos = localPos,
			LocalDirRot = localDirRot,
			DirLength = effectiveLen,
			HasTarget = hasTarget,
			IsVomit = isVomit,
			StepInterval = interval,
			StepAccum = interval
		} );
	}

	/// <summary>
	/// Exact hg_bloodimpact spray (cl_input.lua:70-95, sv_input.lua:1080-1084):
	/// entry back-spray + exit through-spray crimson mist clouds, world-only flying blood droplets,
	/// and immediate world-traced wall &amp; floor blood splatters.
	/// </summary>
	public static void SpawnBloodImpactSpray( Scene scene, Vector3 pos, Vector3 normal, Vector3 dir, float dmg = 25f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;

		var hitDir = (IsFiniteVec( dir ) && dir.LengthSquared > 0.0001f) ? dir.Normal : Vector3.Forward;
		var backDir = (IsFiniteVec( dir ) && dir.LengthSquared > 0.0001f)
			? -hitDir
			: ((IsFiniteVec( normal ) && normal.LengthSquared > 0.0001f) ? normal.Normal : Vector3.Up);
		float safeDmg = float.IsFinite( dmg ) ? Math.Clamp( dmg, 1f, 200f ) : 25f;
		bool heavyHit = safeDmg >= 22f;

		// Compact crisp wet crimson splatter burst (~5-10 HU) + subtle entry mist (~6-11 HU, 0.14-0.32s)
		var entryOrigin = pos + backDir * 3.0f;
		for ( int i = 0; i < 3; i++ )
		{
			SpawnBloodCloud(
				scene,
				entryOrigin + Vector3.Random * 1.5f,
				backDir * Game.Random.Float( 42f, 88f ) + ZMath.VectorRand( -18f, 18f ) + Vector3.Up * Game.Random.Float( 4f, 18f ),
				size: Game.Random.Float( 4.8f, 8.2f ),
				life: Game.Random.Float( 0.14f, 0.24f ),
				inWater: false,
				isSmoke: false,
				isSplatter: true );
		}
		SpawnBloodCloud(
			scene,
			entryOrigin + Vector3.Random * 1.2f,
			backDir * Game.Random.Float( 20f, 38f ) + ZMath.VectorRand( -8f, 8f ),
			size: Game.Random.Float( 5.5f, 9.0f ),
			life: Game.Random.Float( 0.20f, 0.30f ),
			inWater: false,
			isSmoke: false );
		// Exit-cone compact wet splatter + subtle mist on penetrating/strong hits
		if ( safeDmg >= 10f )
		{
			var exitOrigin = pos + hitDir * 8.5f;
			for ( int i = 0; i < 3; i++ )
			{
				SpawnBloodCloud(
					scene,
					exitOrigin + Vector3.Random * 2.0f,
					hitDir * Game.Random.Float( 60f, 125f ) + ZMath.VectorRand( -22f, 22f ) + Vector3.Up * Game.Random.Float( 4f, 18f ),
					size: Game.Random.Float( 5.5f, 9.5f ),
					life: Game.Random.Float( 0.15f, 0.26f ),
					inWater: false,
					isSmoke: false,
					isSplatter: true );
			}
			SpawnBloodCloud(
				scene,
				exitOrigin + Vector3.Random * 1.5f,
				hitDir * Game.Random.Float( 30f, 58f ) + ZMath.VectorRand( -10f, 10f ),
				size: Game.Random.Float( 6.5f, 10.5f ),
				life: Game.Random.Float( 0.22f, 0.32f ),
				inWater: false,
				isSmoke: false );
		}

		// Flying world-only crimson droplets: entry back-spray + exit through-spray
		float maxRoll = Math.Clamp( safeDmg / 12f, 1.2f, 5.5f );
		int iters = Math.Clamp( (int)MathF.Ceiling( Game.Random.Float( 2f, maxRoll + 1f ) * 1.8f ), 4, 12 );
		for ( int i = 0; i < iters; i++ )
		{
			bool isExit = safeDmg >= 8f && (i & 1) == 1;
			var spawnPos = isExit ? (pos + hitDir * 8.5f) : entryOrigin;
			var dropVel = isExit
				? (hitDir * Game.Random.Float( 135f, 310f ) + ZMath.VectorRand( -55f, 55f ) + Vector3.Up * Game.Random.Float( 10f, 55f ))
				: (backDir * Game.Random.Float( 85f, 200f ) + ZMath.VectorRand( -50f, 50f ) + Vector3.Up * Game.Random.Float( 15f, 65f ));
			DripBlood( scene, spawnPos, dropVel, arterial: heavyHit && (i % 3 == 0), size: Game.Random.Float( 0.85f, 1.35f ), randSpread: 0f, worldOnly: true );
		}

		// Immediate quantized wall splatter behind target + floor drop beneath target
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is not null )
		{
			var wallTr = scene.Trace.Ray( pos, pos + hitDir * 155f )
				.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup" )
				.Run();
			if ( wallTr.Hit )
				sys.PlacePooledBloodDecal( wallTr.HitPosition, wallTr.Normal, arterial: heavyHit, sizeMul: Math.Clamp( 1.05f + safeDmg / 75f, 1.0f, 1.65f ), parent: wallTr.GameObject );

			var floorTr = scene.Trace.Ray( pos + Vector3.Up * 4f, pos + Vector3.Down * 105f )
				.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup" )
				.Run();
			if ( floorTr.Hit )
				sys.PlacePooledBloodDecal( floorTr.HitPosition, floorTr.Normal, arterial: false, sizeMul: Math.Clamp( 0.80f + safeDmg / 110f, 0.75f, 1.15f ), parent: floorTr.GameObject );
		}
	}

	public static void SpawnTracer( Scene scene, Vector3 start, Vector3 end, float speed = 25000f, float length = 150f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( start ) || !IsFiniteVec( end ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		var seg = end - start;
		float total = seg.Length;
		if ( total <= 6f ) return;
		var dir = seg / total;
		var s = start + dir * 5f;
		total -= 5f;
		float spd = MathF.Max( speed, 2000f );
		if ( sys._tracers.Count >= MaxTracers )
		{
			sys._tracers[0].Particle?.Kill();
			sys._tracers.RemoveAt( 0 );
		}
		sys._tracers.Add( new TracerBeam
		{
			Start = s,
			End = end,
			Dir = dir,
			Speed = Math.Clamp( length * 60f, 1800f, spd ),
			Born = Time.Now,
			Duration = MathF.Max( total / spd, 0.018f )
		} );
	}

	public static void SpawnBulletDrop( Scene scene, Vector3 pos, Vector3 normal, Vector3 inDir )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) || !IsFiniteVec( normal ) || !IsFiniteVec( inDir ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		if ( sys._bulletDrops.Count >= MaxBulletDrops )
		{
			sys._bulletDrops[0].Particle?.Kill();
			sys._bulletDrops.RemoveAt( 0 );
		}
		var n = normal.LengthSquared > 0.0001f ? normal.Normal : Vector3.Up;
		var d = inDir.LengthSquared > 0.0001f ? inDir.Normal : Vector3.Forward;
		float dot = MathF.Max( MathF.Abs( Vector3.Dot( n, d ) ), 0.2f );
		var refl = (Vector3.Reflect( d, n ) + ZMath.VectorRand( -0.25f, 0.25f )).Normal;
		sys._bulletDrops.Add( new BulletDropSpark
		{
			Pos = pos + n * 1.2f,
			Vel = refl * (Game.Random.Float( 4f, 8f ) * 16f * dot),
			Spin = ZMath.VectorRand( -6f, 6f ),
			Born = Time.Now
		} );
	}

	private void RenderFootprints( float dt )
	{
		var local = ZPlayer.Local;
		bool canSee = local.IsValid() && local.PlayerData?.Profession == ZProfession.Huntsman;
		float now = Time.Now;

		// Exact cl_professions_abilities.lua:83: lifetime scales from 120s down to 10s as footprint pool fills
		float dynLife = 10f + (1f - Math.Min( _footprints.Count / (float)MaxFootprints, 1f )) * 110f;

		// Non-Huntsman fast-path: kill any active particles once, then only sweep expired footprints at 1 Hz!
		if ( !canSee )
		{
			if ( _footprintsHadParticles )
			{
				_footprintsHadParticles = false;
				for ( int i = 0; i < _footprints.Count; i++ )
				{
					var fp = _footprints[i];
					if ( fp.Particle is not null )
					{
						fp.Particle.Kill();
						fp.Particle = null;
						_footprints[i] = fp;
					}
				}
			}
			if ( now < _nextFootprintSweep ) return;
			_nextFootprintSweep = now + 1.0f;
			for ( int i = _footprints.Count - 1; i >= 0; i-- )
			{
				var fp = _footprints[i];
				if ( now - fp.CreatedAt >= MathF.Min( fp.MaxLifetime, dynLife ) )
					_footprints.RemoveAt( i );
			}
			return;
		}

		if ( !EnsureVfxEmitters() ) return;
		// Exact cl_professions_abilities.lua:111-115: lerp Huntsman draw radius 290u (stand) <-> 800u (crouch)
		float targetDistSqr = local.IsCrouching ? FootprintDistCrouchSqr : FootprintDistStandSqr;
		_footprintDrawDistSqr = MathX.Lerp( _footprintDrawDistSqr, targetDistSqr, Math.Clamp( dt * 3f, 0f, 1f ) );
		var plyPos = local.WorldPosition;

		for ( int i = _footprints.Count - 1; i >= 0; i-- )
		{
			var fp = _footprints[i];
			float effectiveLife = MathF.Min( fp.MaxLifetime, dynLife );
			float age = now - fp.CreatedAt;
			if ( age >= effectiveLife )
			{
				fp.Particle?.Kill();
				_footprints.RemoveAt( i );
				continue;
			}

			float distSqr = fp.Pos.DistanceSquared( plyPos );
			if ( distSqr >= _footprintDrawDistSqr )
			{
				if ( fp.Particle is not null )
				{
					fp.Particle.Kill();
					fp.Particle = null;
					_footprints[i] = fp;
				}
				continue;
			}

			var n = fp.Normal.LengthSquared > 0.0001f ? fp.Normal.Normal : Vector3.Up;
			var rawFwd = fp.Fwd.LengthSquared > 0.0001f ? fp.Fwd : Vector3.Forward;
			var tangentFwd = rawFwd - n * Vector3.Dot( rawFwd, n );
			if ( tangentFwd.LengthSquared < 0.0001f )
				tangentFwd = MathF.Abs( n.z ) > 0.95f ? Vector3.Forward : Vector3.Up;
			else
				tangentFwd = tangentFwd.Normal;

			var quadPos = fp.Pos + n * 0.6f;
			var p = fp.Particle;
			if ( p is null )
			{
				p = _footprintFx.Emit( quadPos, 0f );
				if ( p is null ) continue;
				fp.Particle = p;
				_footprints[i] = fp;
				_footprintsHadParticles = true;
			}

			// Realistic human boot sole proportions (~4.8u width x 11.0u length) flush on surface normal + distance fade
			float distFade = Math.Clamp( 1f - distSqr / MathF.Max( _footprintDrawDistSqr, 1f ), 0f, 1f );
			float timeFade = Math.Clamp( (effectiveLife - age) / 10f, 0f, 1f );
			p.Position = quadPos;
			p.Angles = Rotation.LookAt( n, tangentFwd ).Angles();
			p.Size = new Vector3( 4.8f, 11.0f, 1f );
			p.Color = fp.Tint;
			p.Alpha = distFade * timeFade * 0.92f;
		}
	}

	private void PlacePooledBloodDecal( Vector3 pos, Vector3 normal, bool arterial, float sizeMul, GameObject parent = null )
	{
		if ( IsLivingOrCorpseCollider( parent ) ) return;

		// 10-unit quantization grid pools nearby drips cleanly instead of carpeting the floor
		long qx = (long)MathF.Round( pos.x * 0.1f );
		long qy = (long)MathF.Round( pos.y * 0.1f );
		long qz = (long)MathF.Round( pos.z * 0.1f );
		long key = (qx * 73856093L) ^ (qy * 19349663L) ^ (qz * 83492791L);
		if ( _decalCounts.Count > 10000 ) _decalCounts.Clear();
		int cnt = _decalCounts.GetValueOrDefault( key, 0 ) + 1;
		_decalCounts[key] = cnt;
		if ( cnt >= 5 && cnt != 6 && cnt != 10 && cnt != 16 ) return;

		// PIL-measured decal_blood_splatter_01..04 span 75%-97% of the quad (dense core ~35-45%):
		//   cnt=1 (single drip): 9.5-15 HU box -> ~4-6 HU crisp visible drop
		//   cnt=2..3 (medium):   14-28 HU box  -> ~7-12 HU splatter
		//   cnt=4..6 (heavy):    22-42 HU box  -> ~11-18 HU gunshot/arterial wall splatter
		//   cnt=10..16 (puddle): 36-58 HU MAX  -> ~18-28 HU corpse floor pool (never giant lakes!)
		float grow = cnt switch
		{
			1 => 1.00f,
			2 => 1.45f,
			3 => 1.85f,
			4 => 2.30f,
			6 => 2.85f,
			10 => 3.55f,
			_ => 4.20f
		};
		float baseSz = arterial ? Game.Random.Float( 10.5f, 14.0f ) : Game.Random.Float( 9.0f, 12.5f );
		float clampedMul = Math.Clamp( sizeMul, 0.75f, 1.45f );
		float maxForStage = cnt <= 1 ? 20f : (cnt <= 3 ? 30f : (cnt <= 6 ? 42f : 58f));
		float sz = Math.Clamp( baseSz * grow * clampedMul, 9.0f, maxForStage );

		// True physically calibrated dark arterial/venous maroon over core blood_splatter_01..04 (RGB 41,0,0 -> ~0.022 linear):
		// arterial 1.35x -> ~#5D0808 deep crimson; venous 0.85x -> ~#3E0505 dark maroon (NEVER neon ketchup red!)
		var tint = arterial
			? new Color( 1.35f, 0.025f, 0.022f, 0.97f )
			: new Color( 0.85f, 0.018f, 0.018f, 0.96f );

		uint sortLayer = cnt >= 16 ? 5u : cnt >= 10 ? 4u : (uint)Math.Min( cnt, 3 );
		SpawnDecalInternal( pos, normal, sz, tint, isGas: false, sortLayer: sortLayer, parent: parent );
	}

	private void PlacePooledGasDecal( Vector3 pos, Vector3 normal, GameObject parent = null )
	{
		if ( IsLivingOrCorpseCollider( parent ) ) return;

		long qx = (long)MathF.Round( pos.x * 0.1f );
		long qy = (long)MathF.Round( pos.y * 0.1f );
		long qz = (long)MathF.Round( pos.z * 0.1f );
		long key = (qx * 73856093L) ^ (qy * 19349663L) ^ (qz * 83492791L);
		if ( _gasDecalCounts.Count > 4096 ) _gasDecalCounts.Clear();
		int cnt = _gasDecalCounts.GetValueOrDefault( key, 0 ) + 1;
		_gasDecalCounts[key] = cnt;
		if ( cnt > 2 ) return;

		float sz = Game.Random.Float( 24f, 38f ) * (cnt == 2 ? 1.25f : 1f);
		SpawnDecalInternal( pos, normal, sz, new Color( 0.24f, 0.16f, 0.05f, 0.62f ), isGas: true, sortLayer: 0, parent: parent );
	}

	public static void SpawnBloodDecal( Scene scene, Vector3 pos, Vector3 normal, float size = 20f, Color? tint = null, GameObject parent = null )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) || !IsFiniteVec( normal ) ) return;
		if ( IsLivingOrCorpseCollider( parent ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		// blood_splatter_01..04 already span 75-97% of the decal quad: honor caller size directly without inflation
		float adjSize = Math.Clamp( float.IsFinite( size ) ? size : 20f, 8.5f, 56f );
		sys.SpawnDecalInternal( pos, normal, adjSize, tint ?? new Color( 1.05f, 0.020f, 0.020f, 0.96f ), isGas: false, sortLayer: 0, parent: parent );
	}

	private void SpawnDecalInternal( Vector3 pos, Vector3 normal, float size, Color tint, bool isGas, uint sortLayer, GameObject parent = null )
	{
		if ( IsLivingOrCorpseCollider( parent ) ) return;
		EnsureDecalDefinitions();

		DecalDefinition def = null;
		if ( isGas )
			def = _gasDecalDef;
		else if ( _bloodDecalDefs is not null && _bloodDecalDefs.Length > 0 )
			def = Game.Random.FromArray( _bloodDecalDefs );

		if ( def is null )
		{
			var fallbackPath = isGas ? "decals/circle.decal" : Game.Random.FromArray( ZModels.BloodDecals );
			def = ResourceLibrary.Get<DecalDefinition>( fallbackPath );
			if ( def is null ) return;
		}

		// Clamp blood decal tint strictly into realistic dark arterial/venous maroon [0.75..1.45] (kills neon HDR ketchup!)
		var finalTint = tint;
		if ( !isGas )
		{
			finalTint = new Color(
				Math.Clamp( float.IsFinite( finalTint.r ) ? finalTint.r : 1.05f, 0.75f, 1.45f ),
				Math.Clamp( float.IsFinite( finalTint.g ) ? finalTint.g : 0.02f, 0.012f, 0.045f ),
				Math.Clamp( float.IsFinite( finalTint.b ) ? finalTint.b : 0.02f, 0.012f, 0.040f ),
				Math.Clamp( float.IsFinite( finalTint.a ) ? finalTint.a : 0.96f, 0.90f, 0.98f ) );
		}

		var n = normal.LengthSquared > 0.0001f ? normal.Normal : Vector3.Up;
		// Avoid collinear LookAt(-normal, Up) degeneracy on flat horizontal floors/ceilings
		var up = MathF.Abs( n.z ) > 0.95f ? Vector3.Forward : Vector3.Up;

		// Create disabled so Decal.OnEnabled runs once with full config (including Transient registration)
		var go = new GameObject( false, isGas ? "ZGasDecal" : "ZBloodDecal" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.Tags.Add( "effect" );
		// Tight 0.10 HU surface offset + Depth=2.4 HU (±1.2 HU) projects cleanly onto concrete/wood floors & walls
		// WITHOUT slicing 6 HU upward into lying corpses' shirts/sleeves/jeans or standing players' boots!
		go.WorldPosition = pos + n * 0.10f;
		go.WorldRotation = Rotation.LookAt( -n, up );

		// Decal.GetDecalVolume = Vector3(Depth, Size.x * def.Width * Scale, Size.y * def.Height * Scale)
		// Keeping Size = (1, 1) and Scale = worldSize / def.Width yields exact world-unit decal boxes.
		float baseWidth = MathF.Max( def.Width, 1f );
		float worldSize = Math.Clamp( size, 8f, isGas ? 60f : 60f );

		var decal = go.AddComponent<Decal>();
		decal.Decals = new List<DecalDefinition> { def };
		decal.Size = Vector2.One;
		decal.Scale = worldSize / baseWidth;
		decal.Rotation = Game.Random.Float( 0f, 360f );
		decal.Depth = isGas ? 3.2f : 2.4f;
		decal.AttenuationAngle = 0.65f;
		decal.ColorTint = finalTint;
		decal.ColorMix = 1f;
		decal.CoverageAmount = 1f;
		decal.SortLayer = sortLayer;
		// LifeTime = 0 matches core prefabs; lifetime is enforced centrally by _decals timed queue (zero per-decal ZAutoDestroy ticks!)
		decal.LifeTime = 0f;
		decal.Transient = true;

		if ( ShouldParentTo( parent, Scene ) )
			go.SetParent( parent, true );

		go.Enabled = true;

		float now = Time.Now;
		_decals.Enqueue( (go, now + 185f) );
		PruneTimedQueue( _decals, MaxDecals, now );
	}

	public static void DripBlood( Scene scene, Vector3 origin, Vector3 velocity, bool arterial = false, float size = 1f, float randSpread = 0f, bool worldOnly = false, bool isGoreBurst = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( origin ) || !IsFiniteVec( velocity ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		if ( sys._drops.Count >= MaxDrops ) sys.KillDropAt( 0 );

		// Zero double-jitter on directed sprays (arterial squirts, neck fountains, gore bursts, bloodimpact).
		// Apply spread only when explicitly requested (randSpread > 0) or for passive zero-velocity drips.
		var finalVel = velocity;
		if ( randSpread > 0f )
			finalVel += Vector3.Random * randSpread;
		else if ( !isGoreBurst && velocity.LengthSquared < 1f )
			finalVel += Vector3.Random * 12f;

		sys._drops.Add( new BloodDrop
		{
			Pos = origin,
			PrevPos = origin,
			Vel = finalVel,
			Born = Time.Now,
			Life = 6f,
			Size = Math.Clamp( size, 0.4f, isGoreBurst ? 12f : 2.5f ),
			Arterial = arterial,
			WorldOnly = worldOnly,
			IsGoreBurst = isGoreBurst
		} );
	}

	/// <summary>
	/// Exact pulse-modulated arterial squirt wave from cl_main.lua:909-958.
	/// </summary>
	public static void SpawnArterialSquirt( Scene scene, Vector3 origin, Vector3 worldDir, Vector3 boneUp, float pulse, int index )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( origin ) ) return;
		float t = Time.Now;
		float wave = (MathF.Abs( MathF.Sin( 2f * t ) + MathF.Cos( (5f + 2f * index) * t ) + MathF.Sin( (1f + index) * t ) ) * 0.6f + MathF.Sin( 2f * t ) + 4f) * 0.1f;
		var baseDir = (IsFiniteVec( worldDir ) && worldDir.LengthSquared > 0.0001f) ? worldDir.Normal : Vector3.Forward;
		var upVec = (IsFiniteVec( boneUp ) && boneUp.LengthSquared > 0.0001f) ? boneUp.Normal : Vector3.Up;
		float clampedPulse = float.IsFinite( pulse ) ? Math.Clamp( pulse / 70f, 0.1f, 1.5f ) : 1f;
		var dir = baseDir * (100f * clampedPulse);
		var right = Vector3.Cross( baseDir, Vector3.Up );
		if ( right.LengthSquared < 0.01f ) right = Vector3.Right;
		var vel = dir * 5f * wave
			+ right.Normal * (25f * MathF.Sin( 2f * t ) * MathF.Cos( 4f * t ))
			+ upVec * (25f * MathF.Sin( 3f * t ) * MathF.Cos( t ))
			+ Vector3.Random * clampedPulse * 2f;
		DripBlood( scene, origin, vel, true, Game.Random.Float( 0.9f, 1.4f ) );
	}

	/// <summary>
	/// Exact hg.explode(pos, size, force) gore blood burst (cl_input.lua:97-112):
	/// directional droplets + soft blood mist puffs + immediate wall/floor splatters.
	/// </summary>
	public static void SpawnGoreBurst( Scene scene, Vector3 pos, Vector3 force, float size = 0.5f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var safeForce = IsFiniteVec( force ) ? (force.Length > 4000f ? force.Normal * 4000f : force) : Vector3.Zero;
		float clampedSize = Math.Clamp( size, 0.2f, 1.5f );

		int n = Math.Clamp( (int)MathF.Ceiling( 6.5f * clampedSize ), 2, 4 );
		for ( int x = 1; x <= n; x++ )
		{
			for ( int y = 1; y <= n; y++ )
			{
				var rot = new Angles( 30f * y * Game.Random.Float( 0.9f, 1.1f ), 30f * x * Game.Random.Float( 0.9f, 1.1f ), 0f ).ToRotation();
				var dir = rot * Vector3.Down;
				dir.z += Game.Random.Float( 0.5f, 1.5f );
				var vel = safeForce * 0.2f + dir * (220f * clampedSize);
				DripBlood( scene, pos + Vector3.Random * 5f, vel, arterial: false, size: Game.Random.Float( 4f, 7f ), randSpread: 0f, worldOnly: true, isGoreBurst: true );
			}
		}

		// Compact wet gore splatter bursts + subtle crimson mist puffs at burst origin
		for ( int m = 0; m < 4; m++ )
		{
			SpawnBloodCloud(
				scene,
				pos + Vector3.Random * 5f,
				Vector3.Random * Game.Random.Float( 45f, 115f ) + Vector3.Up * Game.Random.Float( 12f, 36f ) + safeForce * 0.02f,
				size: Game.Random.Float( 6.0f, 9.5f ) * Math.Clamp( clampedSize * 1.15f, 0.7f, 1.1f ),
				life: Game.Random.Float( 0.16f, 0.26f ),
				inWater: false,
				isSmoke: false,
				isSplatter: true );
		}
		for ( int m = 0; m < 2; m++ )
		{
			SpawnBloodCloud(
				scene,
				pos + Vector3.Random * 6f,
				Vector3.Random * Game.Random.Float( 14f, 34f ) + Vector3.Up * 6f + safeForce * 0.01f,
				size: Game.Random.Float( 7.0f, 10.5f ) * Math.Clamp( clampedSize * 1.15f, 0.7f, 1.1f ),
				life: Game.Random.Float( 0.24f, 0.40f ),
				inWater: false,
				isSmoke: false );
		}

		// Believable dark-maroon arterial splatter decals around burst (never carpeting half the room)
		for ( int i = 0; i < 3; i++ )
		{
			var dir = (Vector3.Random + Vector3.Down * 0.4f).Normal;
			var tr = scene.Trace.Ray( pos, pos + dir * 150f ).WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup" ).Run();
			if ( tr.Hit ) SpawnBloodDecal( scene, tr.HitPosition, tr.Normal, Game.Random.Float( 16f, 28f ), new Color( 1.15f, 0.025f, 0.022f, 0.96f ), parent: tr.GameObject );
		}
	}

	/// <summary>
	/// Exact SpawnMeatGore (headgib/init_sv.lua): watermelon01_chunk02a.mdl with Phong-clamped dark clotted models/flesh.
	/// </summary>
	public static void SpawnMeatGore( Scene scene, Vector3 pos, int count, Vector3 force, float scale = 1f )
	{
		if ( !scene.IsValid() || Application.IsDedicatedServer || !IsFiniteVec( pos ) ) return;
		int clampedCount = Math.Clamp( count, 0, 7 );
		if ( clampedCount <= 0 ) return;

		var sys = scene.GetSystem<ZBloodSystem>();
		ZGoreChunk.EnsureImpactSoundsPreloaded();
		string mdlPath = ZGModContent.ResolvePath( ZGModAssets.MdlMeatChunk );
		var rawFlesh = ZGModContent.ResolveMaterial( ZGModAssets.MatFlesh );
		// Clamp runaway Source Phong specular on local non-networked gore chunks so they read as dark clotted tissue, never ruby rocks!
		var flesh = rawFlesh is not null ? ZGModContent.GetClampedMaterial( rawFlesh, isNet: false ) : null;
		const string fallback = "models/dev/sphere.vmdl";
		var safeForce = IsFiniteVec( force ) ? force : Vector3.Zero;
		var clampedForce = safeForce.Length > 4000f ? safeForce.Normal * 4000f : safeForce;
		float clampedScale = Math.Clamp( scale, 0.25f, 1.8f );
		var goreTint = new Color( 0.36f, 0.12f, 0.11f );

		for ( int i = 0; i < clampedCount; i++ )
		{
			float realScale = Game.Random.Float( 0.42f, 0.68f ) * clampedScale;
			float fallbackScale = realScale * 0.06f; // sphere.vmdl is 100u diameter

			var go = new GameObject( true, "ZMeatChunk" ) { NetworkMode = NetworkMode.Never };
			go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			go.Tags.Add( "effect" );
			go.Tags.Add( "debris" );
			go.WorldPosition = pos + Vector3.Random * 4f;
			go.WorldRotation = Rotation.Random;

			var chunk = go.AddComponent<ZGoreChunk>();
			var mr = go.AddComponent<ModelRenderer>();
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;
			mr.Tint = goreTint;
			var mdl = ZGModContent.GetModelOrFallback( mdlPath, fallback, l =>
			{
				if ( go.IsValid() && mr.IsValid() )
				{
					mr.Model = l;
					if ( chunk.IsValid() ) chunk.UpdateBaseScale( realScale );
					else go.WorldScale = realScale;
					if ( flesh is not null ) mr.MaterialOverride = flesh;
					mr.Tint = goreTint;
				}
			}, out bool loaded );
			mr.Model = mdl;
			float initScale = loaded ? realScale : fallbackScale;
			go.WorldScale = initScale;
			chunk.InitShrink( initScale, 60f );
			if ( flesh is not null ) mr.MaterialOverride = flesh;

			var col = go.AddComponent<SphereCollider>();
			col.Radius = Math.Max( 1.0f, 1.4f * clampedScale );
			var rb = go.AddComponent<Rigidbody>();
			rb.AngularDamping = 0.4f;
			rb.LinearDamping = 0.1f;
			rb.Velocity = Vector3.Random * Game.Random.Float( 65f, 165f ) + Vector3.Up * Game.Random.Float( 40f, 120f ) + clampedForce * 0.1f;
			rb.AngularVelocity = Vector3.Random * 18f;

			// Exact headgib/init_sv.lua:85 — 60s lifetime with smooth shrink over final 15s
			var life = go.AddComponent<ZAutoDestroy>();
			life.Lifetime = 60f;

			if ( sys is not null )
			{
				sys._chunks.Enqueue( go );
				PruneQueue( sys._chunks, MaxChunks );
			}
		}
	}

	public static void SpawnFootprint( Scene scene, Vector3 pos, Vector3 fwd, float lifetime = 120f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var normal = Vector3.Up;
		var placePos = pos;
		var tr = scene.Trace.Ray( pos + Vector3.Up * 4f, pos + Vector3.Down * 10f )
			.WithoutTags( "player", "ragdoll", "corpse", "effect", "trigger", "pickup" )
			.Run();
		if ( tr.Hit )
		{
			placePos = tr.HitPosition;
			if ( tr.Normal.LengthSquared > 0.0001f ) normal = tr.Normal.Normal;
		}
		SpawnFootprint( scene, placePos, fwd, normal, null, lifetime );
	}

	/// <summary>
	/// Huntsman footprint aligned to ground/ramp/stair surface normal with per-player identity color
	/// (sv_professions_abilities.lua:18-47, cl_professions_abilities.lua:83-126).
	/// </summary>
	public static void SpawnFootprint( Scene scene, Vector3 pos, Vector3 fwd, Vector3 normal, Color? tint = null, float lifetime = 120f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		if ( sys._footprints.Count >= MaxFootprints )
		{
			sys._footprints[0].Particle?.Kill();
			sys._footprints.RemoveAt( 0 );
		}
		var safeNormal = (IsFiniteVec( normal ) && normal.LengthSquared > 0.0001f) ? normal.Normal : Vector3.Up;
		var safeFwd = (IsFiniteVec( fwd ) && fwd.LengthSquared > 0.0001f) ? fwd.Normal : Vector3.Forward;
		sys._footprints.Add( new FootprintMark
		{
			Pos = pos,
			Normal = safeNormal,
			Fwd = safeFwd,
			Tint = tint ?? new Color( 1.2f, 0.35f, 0.1f ),
			CreatedAt = Time.Now,
			MaxLifetime = Math.Clamp( float.IsFinite( lifetime ) ? lifetime : 120f, 5f, 180f )
		} );
	}

	public static void SpawnGasDrop( Scene scene, Vector3 origin, Vector3 velocity )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( origin ) || !IsFiniteVec( velocity ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		if ( sys._drops.Count >= MaxDrops ) sys.KillDropAt( 0 );
		sys._drops.Add( new BloodDrop
		{
			Pos = origin,
			PrevPos = origin,
			Vel = velocity,
			Born = Time.Now,
			Life = 4f,
			Size = Game.Random.Float( 6.5f, 9.5f ),
			IsGas = true
		} );
	}

	public static void AddGasNode( Scene scene, Vector3 pos )
	{
		if ( !Networking.IsHost || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		float now = Time.Now;
		for ( int i = sys._gasNodes.Count - 1; i >= 0; i-- )
		{
			if ( now >= sys._gasNodes[i].BurnUntil ) { sys._gasNodes.RemoveAt( i ); continue; }
			if ( sys._gasNodes[i].Pos.DistanceSquared( pos ) < 144f ) return;
		}
		if ( sys._gasNodes.Count >= 256 ) sys._gasNodes.RemoveAt( 0 );
		sys._gasNodes.Add( new GasNode { Pos = pos, Burning = false, BurnUntil = now + 120f } );
	}

	private static ParticleFloat MakeSeedRange( float min, float max ) => new()
	{
		Type = ParticleFloat.ValueType.Range,
		Evaluation = ParticleFloat.EvaluationType.Seed,
		ConstantA = min,
		ConstantB = max
	};

	private static ParticleFloat MakeLifeCurve( params (float t, float v)[] keys )
	{
		var frames = new Curve.Frame[keys.Length];
		for ( int i = 0; i < keys.Length; i++ )
			frames[i] = new Curve.Frame( keys[i].t, keys[i].v );
		return new ParticleFloat
		{
			Type = ParticleFloat.ValueType.Curve,
			Evaluation = ParticleFloat.EvaluationType.Life,
			CurveA = new Curve( frames )
		};
	}

	private static ParticleGradient MakeLifeGradient( params Color[] colors ) => new()
	{
		Type = ParticleGradient.ValueType.Gradient,
		Evaluation = ParticleGradient.EvaluationType.Life,
		GradientA = Gradient.FromColors( colors )
	};

	private static TagSet MakeCollisionIgnoreTags()
	{
		var ts = new TagSet();
		ts.Add( "effect" );
		ts.Add( "trigger" );
		ts.Add( "pickup" );
		ts.Add( "projectile" );
		return ts;
	}

	private static (ParticleEffect Fx, ParticleSpriteRenderer Renderer) AddBurstLayer(
		GameObject parent, string name, string texturePath, int maxParticles,
		ParticleFloat lifetime, ParticleFloat initialScale, ParticleFloat scaleCurve,
		ParticleGradient colorGradient, ParticleFloat alphaCurve,
		bool additive, bool lighting, float brightness, float depthFeather,
		bool sheetSequence = false, bool fitToLifetime = false, float seqSpeed = 1f,
		bool velocityStretch = false, float stretchTime = 0f, Vector2 stretchLimits = default,
		ParticleSpriteRenderer.BillboardAlignment alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera,
		float camFadeNear = 0f, float camFadeFar = 0f )
	{
		var go = new GameObject( false, name )
		{
			Parent = parent,
			NetworkMode = NetworkMode.Never
		};
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.Tags.Add( "effect" );

		var fx = go.AddComponent<ParticleEffect>();
		fx.MaxParticles = maxParticles;
		fx.Lifetime = lifetime;
		fx.TimeScale = 1f;
		fx.LocalSpace = 0f;
		fx.ApplyShape = true;
		fx.InitialScale = initialScale;
		fx.Scale = scaleCurve;
		fx.ApplyColor = true;
		fx.Tint = Color.White;
		fx.Gradient = colorGradient;
		fx.Brightness = brightness;
		fx.ApplyAlpha = true;
		fx.Alpha = alphaCurve;
		fx.ApplyRotation = true;
		fx.SheetSequence = sheetSequence;
		if ( sheetSequence )
		{
			fx.SequenceId = 0f;
			// NEVER enable SequenceFitToLifetime: Sandbox.Engine divides by LifeTimeRemaining -> -ln(1-t/L) singularity!
			fx.SequenceFitToLifetime = false;
			if ( fitToLifetime )
			{
				fx.SequenceSpeed = 0f;
				fx.SequenceTime = MakeLifeCurve( (0f, 0f), (1f, 0.90f) );
			}
			else
			{
				fx.SequenceTime = MakeSeedRange( 0f, 0.75f );
				fx.SequenceSpeed = seqSpeed;
			}
		}

		var renderer = go.AddComponent<ParticleSpriteRenderer>();
		renderer.ParticleEffect = fx;
		var tex = Texture.Load( texturePath ) ?? Texture.White;
		renderer.Sprite = Sprite.FromTexture( tex );
		renderer.Scale = 1f;
		renderer.Additive = additive;
		renderer.Lighting = lighting;
		renderer.Shadows = false;
		renderer.Opaque = false;
		renderer.Alignment = alignment;
		renderer.DepthFeather = depthFeather;
		if ( camFadeNear > 0f || camFadeFar > 0f )
		{
			renderer.CameraFadeNear = camFadeNear;
			renderer.CameraFadeFar = camFadeFar;
		}
		renderer.VelocityStretch = velocityStretch;
		renderer.StretchTime = stretchTime;
		renderer.StretchLengthLimits = stretchLimits;
		renderer.StretchFadeIn = 0f;

		return (fx, renderer);
	}

	/// <summary>
	/// Multi-layer visceral Z-City / Tarkov explosion VFX (native TimeScale=1 ParticleEffects,
	/// ZERO stock explosion_med.prefab, ZERO RadiusDamage, ZERO PointLight.Shadows):
	/// flash light + pure-white HDR glare, daylight-punchy opaque fireball + additive core,
	/// shockwave rings, radial ground dust skirt, dense rising dark rolling smoke column,
	/// fast + cascading bouncing sparks, glowing fire embers, and colliding ash/rock debris.
	/// </summary>
	public static void SpawnExplosionVfx(
		Scene scene, Vector3 pos, Vector3 blastDir, float radius = 280f,
		bool ignite = false, bool underwater = false, bool isFlashbang = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		float s = Math.Clamp( (float.IsFinite( radius ) ? radius : 280f) / 260f, 0.7f, 2.4f );
		bool directional = IsFiniteVec( blastDir ) && blastDir.LengthSquared > 0.01f;
		var dirBias = directional ? blastDir.Normal : Vector3.Up;
		var ignoreTags = MakeCollisionIgnoreTags();

		var root = new GameObject( false, isFlashbang ? "ZFlashbangVfx" : "ZExplosionVfx" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = pos,
			WorldRotation = Rotation.Identity
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );

		// 1. Intense short-lived flash PointLight (strictly Shadows = false!)
		var lightGo = new GameObject( false, "FlashLight" )
		{
			Parent = root,
			NetworkMode = NetworkMode.Never,
			LocalPosition = Vector3.Up * (10f * s)
		};
		lightGo.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var pl = lightGo.AddComponent<PointLight>();
		pl.Shadows = false;
		pl.Radius = (isFlashbang ? 480f : underwater ? 260f : 420f) * s;
		pl.Attenuation = 1.5f;
		Color flashColor = isFlashbang
			? new Color( 1.0f, 0.98f, 0.95f ) * 9.5f
			: underwater
				? new Color( 0.65f, 0.90f, 1.0f ) * (4.0f * s)
				: new Color( 1.0f, 0.72f, 0.34f ) * ((ignite ? 7.2f : 5.6f) * MathF.Sqrt( s ));
		pl.LightColor = flashColor;
		var flashDecay = lightGo.AddComponent<ZExplosionFlashLight>();
		flashDecay.BaseColor = flashColor;
		flashDecay.Duration = isFlashbang ? 0.12f : ignite ? 0.22f : 0.15f;
		lightGo.Enabled = true;

		if ( isFlashbang )
		{
			// Blinding pure-white additive glare core (particle_glow_04 is neutral white, unlike green light_glow_04!)
			var (glareFx, _) = AddBurstLayer(
				root, "FlashGlare", "textures/particles/particle_glow_04.vtex", 8,
				lifetime: MakeSeedRange( 0.08f, 0.15f ),
				initialScale: MakeSeedRange( 140f * s, 250f * s ),
				scaleCurve: MakeLifeCurve( (0f, 0.55f), (0.25f, 1.0f), (1f, 0.15f) ),
				colorGradient: MakeLifeGradient( Color.White, new Color( 0.88f, 0.95f, 1.0f ) ),
				alphaCurve: MakeLifeCurve( (0f, 1f), (0.35f, 0.85f), (1f, 0f) ),
				additive: true, lighting: false, brightness: 22.0f, depthFeather: 16f );
			var gEm = glareFx.GameObject.AddComponent<ParticleSphereEmitter>();
			gEm.Loop = false; gEm.Duration = 0.05f; gEm.Burst = 4; gEm.Radius = 6f;
			glareFx.GameObject.Enabled = true;

			// Crisp white-blue flash sparks with trigger-safe collision ignore
			var (spFx, _) = AddBurstLayer(
				root, "FlashSparks", "textures/particles/sparks.vtex", 64,
				lifetime: MakeSeedRange( 0.24f, 0.78f ),
				initialScale: MakeSeedRange( 1.6f * s, 3.2f * s ),
				scaleCurve: MakeLifeCurve( (0f, 1f), (1f, 0.2f) ),
				colorGradient: MakeLifeGradient( Color.White, new Color( 0.84f, 0.94f, 1.0f ), new Color( 1.0f, 0.74f, 0.36f ) ),
				alphaCurve: MakeLifeCurve( (0f, 1f), (0.7f, 0.75f), (1f, 0f) ),
				additive: true, lighting: false, brightness: 14.0f, depthFeather: 0f,
				velocityStretch: true, stretchTime: 0.022f, stretchLimits: new Vector2( 2.5f, 22f ) );
			spFx.Force = true; spFx.ForceDirection = new Vector3( 0f, 0f, -620f ); spFx.ForceSpace = ParticleEffect.SimulationSpace.World;
			spFx.Collision = true; spFx.CollisionIgnore = ignoreTags; spFx.Bounce = 0.70f; spFx.Friction = 0.25f; spFx.CollisionRadius = 1f;
			var spEm = spFx.GameObject.AddComponent<ParticleSphereEmitter>();
			spEm.Loop = false; spEm.Duration = 0.05f; spEm.Burst = 48; spEm.Radius = 6f;
			spEm.RadialVelocity = MakeSeedRange( 280f * s, 820f * s );
			spFx.GameObject.Enabled = true;

			// Small sharp smoke pop
			var (smFx, _) = AddBurstLayer(
				root, "FlashSmoke", "textures/particles/smoke/smoke_burst_d.vtex", 16,
				lifetime: MakeSeedRange( 0.65f, 1.45f ),
				initialScale: MakeSeedRange( 32f * s, 60f * s ),
				scaleCurve: MakeLifeCurve( (0f, 0.35f), (0.3f, 0.9f), (1f, 1.25f) ),
				colorGradient: MakeLifeGradient( new Color( 0.88f, 0.88f, 0.90f ), new Color( 0.68f, 0.68f, 0.72f ) ),
				alphaCurve: MakeLifeCurve( (0f, 0.55f), (0.4f, 0.35f), (1f, 0f) ),
				additive: false, lighting: true, brightness: 1.0f, depthFeather: 16f,
				sheetSequence: true, fitToLifetime: true );
			smFx.Damping = 4.2f;
			smFx.InitialRoll = MakeSeedRange( 0f, 360f );
			var smEm = smFx.GameObject.AddComponent<ParticleSphereEmitter>();
			smEm.Loop = false; smEm.Duration = 0.05f; smEm.Burst = 10; smEm.Radius = 8f;
			smEm.RadialVelocity = MakeSeedRange( 90f, 220f );
			smFx.GameObject.Enabled = true;

			var fLife = root.AddComponent<ZAutoDestroy>();
			fLife.Lifetime = 2.5f;
			root.Enabled = true;
			if ( sys is not null ) { sys._fx.Enqueue( root ); PruneQueue( sys._fx, MaxFx ); }
			return;
		}

		if ( underwater )
		{
			// Underwater detonation: core splash_large prefab (sound stripped) + tall geyser plume + bubble shock ring
			SpawnPrefabFx( scene, "prefabs/effects/water/splash_large.prefab", pos, Rotation.Identity, 4.0f, Math.Clamp( s * 1.15f, 0.8f, 2.2f ) );

			var (geyserFx, _) = AddBurstLayer(
				root, "WaterGeyser", "textures/particles/fluid/watersplash-1.vtex", 36,
				lifetime: MakeSeedRange( 0.95f, 2.1f ),
				initialScale: MakeSeedRange( 55f * s, 120f * s ),
				scaleCurve: MakeLifeCurve( (0f, 0.35f), (0.25f, 1.0f), (1f, 1.55f) ),
				colorGradient: MakeLifeGradient( new Color( 0.92f, 0.97f, 1.0f ), new Color( 0.72f, 0.86f, 0.92f ) ),
				alphaCurve: MakeLifeCurve( (0f, 0.80f), (0.45f, 0.65f), (1f, 0f) ),
				additive: false, lighting: true, brightness: 1.0f, depthFeather: 24f );
			geyserFx.Force = true; geyserFx.ForceDirection = new Vector3( 0f, 0f, -720f ); geyserFx.ForceSpace = ParticleEffect.SimulationSpace.World;
			geyserFx.Damping = 1.4f;
			geyserFx.InitialRoll = MakeSeedRange( 0f, 360f );
			geyserFx.InitialVelocity = new ParticleVector3 { X = MakeSeedRange( -90f * s, 90f * s ), Y = MakeSeedRange( -90f * s, 90f * s ), Z = MakeSeedRange( 260f * s, 560f * s ) };
			var gEm = geyserFx.GameObject.AddComponent<ParticleSphereEmitter>();
			gEm.Loop = false; gEm.Duration = 0.08f; gEm.Burst = 26; gEm.Radius = 18f * s;
			geyserFx.GameObject.Enabled = true;

			var (ringFx, _) = AddBurstLayer(
				root, "WaterShockRing", "textures/particles/ring_wave_radial.vtex", 4,
				lifetime: MakeSeedRange( 0.22f, 0.38f ),
				initialScale: MakeSeedRange( 200f * s, 300f * s ),
				scaleCurve: MakeLifeCurve( (0f, 0.12f), (0.35f, 0.72f), (1f, 1.0f) ),
				colorGradient: MakeLifeGradient( new Color( 0.85f, 0.96f, 1.0f ), new Color( 0.55f, 0.80f, 0.90f ) ),
				alphaCurve: MakeLifeCurve( (0f, 0.65f), (0.4f, 0.30f), (1f, 0f) ),
				additive: true, lighting: false, brightness: 1.8f, depthFeather: 18f,
				alignment: ParticleSpriteRenderer.BillboardAlignment.Particle );
			ringFx.InitialPitch = 90f;
			var rEm = ringFx.GameObject.AddComponent<ParticleSphereEmitter>();
			rEm.Loop = false; rEm.Duration = 0.05f; rEm.Burst = 2; rEm.Radius = 2f;
			ringFx.GameObject.Enabled = true;

			var wLife = root.AddComponent<ZAutoDestroy>();
			wLife.Lifetime = 5.0f;
			root.Enabled = true;
			if ( sys is not null ) { sys._fx.Enqueue( root ); PruneQueue( sys._fx, MaxFx ); }
			return;
		}

		// 2. Blinding orange-white HDR glare flash (0.0-0.16s; particle_glow_04 is pure white!)
		var (glare, _) = AddBurstLayer(
			root, "HotGlare", "textures/particles/particle_glow_04.vtex", 8,
			lifetime: MakeSeedRange( 0.08f, 0.16f ),
			initialScale: MakeSeedRange( 155f * s, 270f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.55f), (0.25f, 1.0f), (1f, 0.22f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.96f, 0.84f ), new Color( 1.0f, 0.60f, 0.16f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.95f), (0.30f, 0.72f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 22.0f, depthFeather: 18f );
		var glareEm = glare.GameObject.AddComponent<ParticleSphereEmitter>();
		glareEm.Loop = false; glareEm.Duration = 0.05f; glareEm.Burst = 4; glareEm.Radius = 8f * s;
		glare.GameObject.Enabled = true;

		// 3. Daylight-punchy alpha-blended blazing fireball body (occludes bright sky/concrete behind it!)
		//    + HDR additive incandescent bloom heart (0.0-0.75s)
		string fireTex = Game.Random.Int( 0, 2 ) switch
		{
			0 => "textures/particles/flame/explosion/explosion_01.vtex",
			1 => "textures/particles/flame/explosion/explosion_02.vtex",
			_ => "textures/particles/flame/explosion/explosion_03.vtex"
		};
		var (fireFx, _) = AddBurstLayer(
			root, "FireballBody", fireTex, 36,
			lifetime: MakeSeedRange( ignite ? 0.45f : 0.34f, ignite ? 0.92f : 0.68f ),
			initialScale: MakeSeedRange( 76f * s, 150f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.32f), (0.18f, 0.92f), (0.65f, 1.22f), (1f, 1.42f) ),
			colorGradient: MakeLifeGradient(
				new Color( 1.0f, 0.94f, 0.70f ),
				new Color( 1.0f, 0.52f, 0.10f ),
				new Color( 0.78f, 0.16f, 0.02f ),
				new Color( 0.12f, 0.08f, 0.06f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.96f), (0.35f, 0.92f), (0.72f, 0.55f), (1f, 0f) ),
			additive: false, lighting: false, brightness: 26.0f, depthFeather: 20f,
			sheetSequence: true, fitToLifetime: true );
		fireFx.Damping = 4.0f;
		fireFx.Force = true; fireFx.ForceDirection = new Vector3( 0f, 0f, 92f ); fireFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		fireFx.InitialRoll = MakeSeedRange( 0f, 360f );
		fireFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -45f, 45f ) };
		if ( directional )
			fireFx.InitialVelocity = dirBias * (210f * s);
		var fireEm = fireFx.GameObject.AddComponent<ParticleSphereEmitter>();
		fireEm.Loop = false; fireEm.Duration = 0.06f; fireEm.Burst = ignite ? 24 : 18;
		fireEm.Radius = 15f * s; fireEm.RadialVelocity = MakeSeedRange( 80f * s, 235f * s );
		fireFx.GameObject.Enabled = true;

		var (coreFx, _) = AddBurstLayer(
			root, "FireCore", "textures/particles/flame/explosion/explosion_02.vtex", 16,
			lifetime: MakeSeedRange( 0.16f, 0.32f ),
			initialScale: MakeSeedRange( 52f * s, 96f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.38f), (0.28f, 1.0f), (1f, 1.2f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.98f, 0.88f ), new Color( 1.0f, 0.62f, 0.14f ), new Color( 0.65f, 0.14f, 0.02f ) ),
			alphaCurve: MakeLifeCurve( (0f, 1f), (0.4f, 0.85f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 20.0f, depthFeather: 16f,
			sheetSequence: true, fitToLifetime: true );
		coreFx.Damping = 5.0f;
		coreFx.InitialRoll = MakeSeedRange( 0f, 360f );
		var coreEm = coreFx.GameObject.AddComponent<ParticleSphereEmitter>();
		coreEm.Loop = false; coreEm.Duration = 0.05f; coreEm.Burst = 10;
		coreEm.Radius = 9f * s; coreEm.RadialVelocity = MakeSeedRange( 35f * s, 110f * s );
		coreFx.GameObject.Enabled = true;

		// 4. Fast expanding shockwave pressure rings (ground-aligned + billboard, 0.0-0.25s)
		var (shockGroundFx, _) = AddBurstLayer(
			root, "ShockRingGround", "textures/particles/ring_wave_radial.vtex", 4,
			lifetime: MakeSeedRange( 0.18f, 0.25f ),
			initialScale: MakeSeedRange( 260f * s, 350f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.08f), (0.30f, 0.68f), (1f, 1.0f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.90f, 0.76f ), new Color( 0.80f, 0.74f, 0.68f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.50f), (0.35f, 0.24f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 1.8f, depthFeather: 12f,
			alignment: ParticleSpriteRenderer.BillboardAlignment.Particle );
		shockGroundFx.GameObject.LocalPosition = Vector3.Up * 6f;
		shockGroundFx.InitialPitch = 90f;
		var sgEm = shockGroundFx.GameObject.AddComponent<ParticleSphereEmitter>();
		sgEm.Loop = false; sgEm.Duration = 0.04f; sgEm.Burst = 1; sgEm.Radius = 1f;
		shockGroundFx.GameObject.Enabled = true;

		var (shockCamFx, _) = AddBurstLayer(
			root, "ShockRingBillboard", "textures/particles/ring_wave_radial.vtex", 4,
			lifetime: MakeSeedRange( 0.16f, 0.22f ),
			initialScale: MakeSeedRange( 210f * s, 290f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.10f), (0.35f, 0.75f), (1f, 1.0f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.88f, 0.72f ), new Color( 0.75f, 0.70f, 0.65f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.36f), (0.35f, 0.18f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 1.5f, depthFeather: 16f );
		var scEm = shockCamFx.GameObject.AddComponent<ParticleSphereEmitter>();
		scEm.Loop = false; scEm.Duration = 0.04f; scEm.Burst = 1; scEm.Radius = 1f;
		shockCamFx.GameObject.Enabled = true;

		// 5. Radial ground dust skirt expanding outward along the floor (0.0-2.9s)
		//    smoke_burst_d.vtex averages dark RGB(54,54,54), so warm-light tint prevents double-darkening.
		var (dustFx, _) = AddBurstLayer(
			root, "GroundDustSkirt", "textures/particles/smoke/smoke_burst_d.vtex", 36,
			lifetime: MakeSeedRange( 1.4f, 2.9f ),
			initialScale: MakeSeedRange( 72f * s, 132f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.34f), (0.20f, 0.85f), (1f, 1.38f) ),
			colorGradient: MakeLifeGradient( new Color( 0.84f, 0.80f, 0.74f ), new Color( 0.64f, 0.60f, 0.56f ), new Color( 0.50f, 0.48f, 0.46f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.18f), (0.12f, 0.72f), (0.65f, 0.38f), (1f, 0f) ),
			additive: false, lighting: true, brightness: 1.0f, depthFeather: 24f,
			sheetSequence: true, fitToLifetime: true );
		dustFx.GameObject.LocalPosition = Vector3.Up * 8f;
		dustFx.Damping = 3.6f;
		dustFx.ConstantMovement = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( 8f, 20f ) };
		dustFx.InitialRoll = MakeSeedRange( 0f, 360f );
		dustFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -32f, 32f ) };
		var dustEm = dustFx.GameObject.AddComponent<ParticleRingEmitter>();
		dustEm.Loop = false; dustEm.Duration = 0.06f; dustEm.Burst = 24;
		dustEm.Radius = 16f * s; dustEm.VelocityFromCenter = MakeSeedRange( 210f * s, 460f * s );
		dustFx.GameObject.Enabled = true;

		// 6. Dense cohesive rising dark charcoal rolling smoke column (0.03-8.5s)
		var (smokeFx, _) = AddBurstLayer(
			root, "RollingSmokeColumn", "textures/particles/smoke/smoke_loop_d.vtex", 56,
			lifetime: MakeSeedRange( 4.2f, 8.5f ),
			initialScale: MakeSeedRange( 95f * s, 185f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.34f), (0.16f, 0.82f), (0.60f, 1.28f), (1f, 1.65f) ),
			colorGradient: MakeLifeGradient(
				new Color( 0.34f, 0.22f, 0.13f ),
				new Color( 0.14f, 0.14f, 0.14f ),
				new Color( 0.17f, 0.17f, 0.18f ),
				new Color( 0.22f, 0.22f, 0.23f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0f), (0.08f, 0.90f), (0.58f, 0.68f), (1f, 0f) ),
			additive: false, lighting: true, brightness: 1.0f, depthFeather: 32f,
			sheetSequence: true, fitToLifetime: false, seqSpeed: 0.65f );
		smokeFx.Damping = 1.75f;
		smokeFx.ConstantMovement = new ParticleVector3 { X = MakeSeedRange( -10f, 10f ), Y = MakeSeedRange( -10f, 10f ), Z = MakeSeedRange( 32f, 58f ) };
		smokeFx.InitialRoll = MakeSeedRange( 0f, 360f );
		smokeFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -24f, 24f ) };
		smokeFx.InitialVelocity = directional
			? (ParticleVector3)(dirBias * (150f * s) + Vector3.Up * (95f * s))
			: new ParticleVector3 { X = MakeSeedRange( -32f * s, 32f * s ), Y = MakeSeedRange( -32f * s, 32f * s ), Z = MakeSeedRange( 110f * s, 235f * s ) };
		var smokeEm = smokeFx.GameObject.AddComponent<ParticleSphereEmitter>();
		smokeEm.Loop = false; smokeEm.Delay = 0.03f; smokeEm.Duration = 0.10f; smokeEm.Burst = 44;
		smokeEm.Radius = 18f * s; smokeEm.RadialVelocity = MakeSeedRange( 35f * s, 105f * s );
		smokeFx.GameObject.Enabled = true;

		// 7. Fast shrapnel sparks + slower cascading bouncing spark shower + glowing embers (0.0-2.8s)
		var (sparkFx, _) = AddBurstLayer(
			root, "BlastSparks", "textures/particles/sparks.vtex", 110,
			lifetime: MakeSeedRange( 0.35f, 1.45f ),
			initialScale: MakeSeedRange( 2.0f * s, 4.2f * s ),
			scaleCurve: MakeLifeCurve( (0f, 1.0f), (0.7f, 0.6f), (1f, 0.15f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.96f, 0.80f ), new Color( 1.0f, 0.62f, 0.16f ), new Color( 0.90f, 0.24f, 0.04f ) ),
			alphaCurve: MakeLifeCurve( (0f, 1f), (0.65f, 0.85f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 18.0f, depthFeather: 0f,
			velocityStretch: true, stretchTime: 0.024f, stretchLimits: new Vector2( 2.8f, 30f ) );
		sparkFx.Force = true; sparkFx.ForceDirection = new Vector3( 0f, 0f, -760f ); sparkFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		sparkFx.Collision = true; sparkFx.CollisionIgnore = ignoreTags; sparkFx.Bounce = 0.62f; sparkFx.Friction = 0.30f; sparkFx.CollisionRadius = 1.2f;
		sparkFx.InitialVelocity = directional ? (dirBias * (420f * s)) : (Vector3.Up * (140f * s));
		var sparkEm = sparkFx.GameObject.AddComponent<ParticleSphereEmitter>();
		sparkEm.Loop = false; sparkEm.Duration = 0.06f; sparkEm.Burst = ignite ? 90 : 70;
		sparkEm.Radius = 10f * s; sparkEm.RadialVelocity = MakeSeedRange( 400f * s, 1180f * s );
		sparkFx.GameObject.Enabled = true;

		var (cascadeFx, _) = AddBurstLayer(
			root, "CascadeSparks", "textures/particles/sparks.vtex", 64,
			lifetime: MakeSeedRange( 0.65f, 2.0f ),
			initialScale: MakeSeedRange( 2.5f * s, 5.2f * s ),
			scaleCurve: MakeLifeCurve( (0f, 1.0f), (0.75f, 0.65f), (1f, 0.15f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.92f, 0.66f ), new Color( 1.0f, 0.54f, 0.12f ), new Color( 0.82f, 0.18f, 0.02f ) ),
			alphaCurve: MakeLifeCurve( (0f, 1f), (0.75f, 0.85f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 24.0f, depthFeather: 0f,
			velocityStretch: true, stretchTime: 0.028f, stretchLimits: new Vector2( 2.5f, 22f ) );
		cascadeFx.Force = true; cascadeFx.ForceDirection = new Vector3( 0f, 0f, -720f ); cascadeFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		cascadeFx.Collision = true; cascadeFx.CollisionIgnore = ignoreTags; cascadeFx.Bounce = 0.65f; cascadeFx.Friction = 0.25f; cascadeFx.CollisionRadius = 1.2f;
		cascadeFx.InitialVelocity = directional ? (dirBias * (210f * s) + Vector3.Up * (160f * s)) : (Vector3.Up * (190f * s));
		var cascadeEm = cascadeFx.GameObject.AddComponent<ParticleSphereEmitter>();
		cascadeEm.Loop = false; cascadeEm.Duration = 0.08f; cascadeEm.Burst = ignite ? 55 : 42;
		cascadeEm.Radius = 12f * s; cascadeEm.RadialVelocity = MakeSeedRange( 140f * s, 360f * s );
		cascadeFx.GameObject.Enabled = true;

		// fire_embers3.vtex has 17.6% visual coverage (vs invisible 1.0% 3px flame/ember.vtex)
		var (emberFx, _) = AddBurstLayer(
			root, "FloatingEmbers", "textures/particles/flame/fire_embers3.vtex", 48,
			lifetime: MakeSeedRange( 1.3f, 2.9f ),
			initialScale: MakeSeedRange( 4.5f * s, 9.5f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.85f), (0.4f, 1.0f), (1f, 0.15f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.82f, 0.28f ), new Color( 1.0f, 0.38f, 0.06f ), new Color( 0.60f, 0.10f, 0.01f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.95f), (0.65f, 0.78f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 18.0f, depthFeather: 0f );
		emberFx.Damping = 2.0f;
		emberFx.ConstantMovement = new ParticleVector3 { X = MakeSeedRange( -30f, 30f ), Y = MakeSeedRange( -30f, 30f ), Z = MakeSeedRange( 24f, 56f ) };
		emberFx.InitialRoll = MakeSeedRange( 0f, 360f );
		var emberEm = emberFx.GameObject.AddComponent<ParticleSphereEmitter>();
		emberEm.Loop = false; emberEm.Delay = 0.04f; emberEm.Duration = 0.12f; emberEm.Burst = ignite ? 42 : 30;
		emberEm.Radius = 22f * s; emberEm.RadialVelocity = MakeSeedRange( 95f * s, 280f * s );
		emberFx.GameObject.Enabled = true;

		// 8. Flying spinning concrete/dirt debris chunks (fleck_ash1.vtex cov=24.3% vs invisible 0.5% particle_debris_02!)
		var (debrisFx, _) = AddBurstLayer(
			root, "BlastDebris", "textures/particles/flame/fleck_ash1.vtex", 56,
			lifetime: MakeSeedRange( 1.1f, 2.8f ),
			initialScale: MakeSeedRange( 5.5f * s, 14.0f * s ),
			scaleCurve: MakeLifeCurve( (0f, 1f), (0.85f, 1f), (1f, 0.2f) ),
			colorGradient: MakeLifeGradient( new Color( 0.34f, 0.32f, 0.30f ), new Color( 0.22f, 0.21f, 0.20f ) ),
			alphaCurve: MakeLifeCurve( (0f, 1f), (0.82f, 1f), (1f, 0f) ),
			additive: false, lighting: true, brightness: 1.0f, depthFeather: 0f );
		debrisFx.Force = true; debrisFx.ForceDirection = new Vector3( 0f, 0f, -780f ); debrisFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		debrisFx.Collision = true; debrisFx.CollisionIgnore = ignoreTags; debrisFx.Bounce = 0.42f; debrisFx.Friction = 0.65f; debrisFx.CollisionRadius = 2f;
		debrisFx.InitialRoll = MakeSeedRange( 0f, 360f );
		debrisFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -380f, 380f ) };
		debrisFx.InitialVelocity = directional ? (dirBias * (340f * s) + Vector3.Up * (170f * s)) : (Vector3.Up * (220f * s));
		var debrisEm = debrisFx.GameObject.AddComponent<ParticleSphereEmitter>();
		debrisEm.Loop = false; debrisEm.Duration = 0.06f; debrisEm.Burst = 42;
		debrisEm.Radius = 14f * s; debrisEm.RadialVelocity = MakeSeedRange( 260f * s, 880f * s );
		debrisFx.GameObject.Enabled = true;

		var auto = root.AddComponent<ZAutoDestroy>();
		auto.Lifetime = 10f;
		root.Enabled = true;

		if ( sys is not null )
		{
			sys._fx.Enqueue( root );
			PruneQueue( sys._fx, MaxFx );
		}
	}

	/// <summary>
	/// Native persistent scorch mark decal (NO 1s TemporaryEffect self-destruct; Depth=12f covers floor/wall seams).
	/// </summary>
	public static void SpawnScorchDecal( Scene scene, Vector3 pos, Vector3 normal, float worldDiameter = 128f, float lifetime = 60f, GameObject parent = null )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) || !IsFiniteVec( normal ) ) return;
		if ( IsLivingOrCorpseCollider( parent ) ) return;

		string path = Game.Random.Float() < 0.7f
			? "decals/scorchmarks/decal_scorchmark_01.decal"
			: "decals/scorchmarks/decal_scorchmark_02.decal";
		var def = ResourceLibrary.Get<DecalDefinition>( path )
			?? ResourceLibrary.Get<DecalDefinition>( "decals/scorchmarks/decal_scorchmark_01.decal" );
		if ( def is null ) return;

		var n = normal.LengthSquared > 0.0001f ? normal.Normal : Vector3.Up;
		var up = MathF.Abs( n.z ) > 0.95f ? Vector3.Forward : Vector3.Up;
		float clampedDiam = Math.Clamp( float.IsFinite( worldDiameter ) ? worldDiameter : 128f, 24f, 340f );
		float clampedLife = Math.Clamp( float.IsFinite( lifetime ) ? lifetime : 60f, 5f, 180f );
		float baseWidth = MathF.Max( def.Width, 1f );

		var go = new GameObject( false, "ZScorchDecal" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.Tags.Add( "effect" );
		go.WorldPosition = pos + n * 0.35f;
		go.WorldRotation = Rotation.LookAt( -n, up );

		var decal = go.AddComponent<Decal>();
		decal.Decals = new List<DecalDefinition> { def };
		decal.Size = Vector2.One;
		decal.Scale = clampedDiam / baseWidth;
		decal.Rotation = Game.Random.Float( 0f, 360f );
		decal.Depth = 12f;
		decal.AttenuationAngle = 0.72f;
		decal.ColorTint = new Color( 0.90f, 0.90f, 0.90f, 0.96f );
		decal.ColorMix = 1f;
		decal.CoverageAmount = 1f;
		decal.SortLayer = 1;
		decal.LifeTime = 0f;
		decal.Transient = true;

		if ( ShouldParentTo( parent, scene ) )
			go.SetParent( parent, true );

		go.Enabled = true;

		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is not null )
		{
			float now = Time.Now;
			sys._impactDecals.Enqueue( (go, now + clampedLife) );
			PruneTimedQueue( sys._impactDecals, MaxImpactDecals, now );
		}
	}

	/// <summary>
	/// Instant 100% s&amp;box-core bouncing spark burst (replaces slow continuous addons/content sparks_light/heavy prefabs).
	/// </summary>
	public static void SpawnSparkBurst( Scene scene, Vector3 pos, Rotation rot, float scale = 1f, bool heavy = false, float lifetime = 1.2f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		float s = Math.Clamp( float.IsFinite( scale ) ? scale : 1f, 0.2f, 4.0f );
		float life = Math.Clamp( float.IsFinite( lifetime ) ? lifetime : 1.2f, 0.3f, 3.5f );
		var fwd = IsFiniteVec( rot.Forward ) && rot.Forward.LengthSquared > 0.0001f ? rot.Forward.Normal : Vector3.Up;

		var root = new GameObject( false, heavy ? "ZSparkBurstHeavy" : "ZSparkBurst" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = pos,
			WorldRotation = Rotation.Identity
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );

		// Brief white-gold flash speck at impact point
		var (glowFx, _) = AddBurstLayer(
			root, "SparkGlow", "textures/particles/particle_glow_04.vtex", 4,
			lifetime: MakeSeedRange( 0.04f, 0.08f ),
			initialScale: MakeSeedRange( (heavy ? 16f : 9f) * s, (heavy ? 28f : 16f) * s ),
			scaleCurve: MakeLifeCurve( (0f, 1f), (1f, 0.1f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.96f, 0.82f ), new Color( 1.0f, 0.65f, 0.18f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.95f), (1f, 0f) ),
			additive: true, lighting: false, brightness: heavy ? 16.0f : 11.0f, depthFeather: 4f );
		var gEm = glowFx.GameObject.AddComponent<ParticleSphereEmitter>();
		gEm.Loop = false; gEm.Duration = 0.04f; gEm.Burst = 1; gEm.Radius = 1f;
		glowFx.GameObject.Enabled = true;

		// Instant bouncing velocity-stretched sparks
		var (spFx, _) = AddBurstLayer(
			root, "SparkStreaks", "textures/particles/sparks.vtex", heavy ? 48 : 28,
			lifetime: MakeSeedRange( 0.18f, MathF.Min( life, 0.95f ) ),
			initialScale: MakeSeedRange( (heavy ? 1.6f : 1.2f) * s, (heavy ? 3.2f : 2.4f) * s ),
			scaleCurve: MakeLifeCurve( (0f, 1f), (0.7f, 0.6f), (1f, 0.15f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.96f, 0.82f ), new Color( 1.0f, 0.64f, 0.16f ), new Color( 0.88f, 0.24f, 0.04f ) ),
			alphaCurve: MakeLifeCurve( (0f, 1f), (0.65f, 0.82f), (1f, 0f) ),
			additive: true, lighting: false, brightness: heavy ? 18.0f : 14.0f, depthFeather: 0f,
			velocityStretch: true, stretchTime: 0.022f, stretchLimits: new Vector2( 2.0f, 20f ) );
		spFx.Force = true; spFx.ForceDirection = new Vector3( 0f, 0f, -680f ); spFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		spFx.Collision = true; spFx.CollisionIgnore = MakeCollisionIgnoreTags(); spFx.Bounce = 0.62f; spFx.Friction = 0.25f; spFx.CollisionRadius = 0.8f;
		spFx.InitialVelocity = fwd * ((heavy ? 240f : 155f) * s) + Vector3.Up * (45f * s);
		var spEm = spFx.GameObject.AddComponent<ParticleSphereEmitter>();
		spEm.Loop = false; spEm.Duration = 0.04f; spEm.Burst = heavy ? 36 : 18;
		spEm.Radius = 2.5f * s; spEm.RadialVelocity = MakeSeedRange( (heavy ? 130f : 85f) * s, (heavy ? 420f : 260f) * s );
		spFx.GameObject.Enabled = true;

		var auto = root.AddComponent<ZAutoDestroy>();
		auto.Lifetime = Math.Clamp( life, 0.45f, 3.5f );
		root.Enabled = true;

		if ( sys is not null )
		{
			sys._fx.Enqueue( root );
			PruneQueue( sys._fx, MaxFx );
		}
	}

	/// <summary>
	/// 100% s&amp;box-core orange-gold fire splash burst (or directional fiery cone for RPG backblast / angled hits),
	/// replacing addons/content's sideways blue-propane flame_burst.prefab.
	/// </summary>
	public static void SpawnFlameSplash( Scene scene, Vector3 pos, Rotation rot, float scale = 1f, float lifetime = 1.6f, bool directional = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		float s = Math.Clamp( float.IsFinite( scale ) ? scale : 1f, 0.2f, 4.0f );
		float life = Math.Clamp( float.IsFinite( lifetime ) ? lifetime : 1.6f, 0.25f, 4.0f );
		var fwd = IsFiniteVec( rot.Forward ) && rot.Forward.LengthSquared > 0.0001f ? rot.Forward.Normal : Vector3.Up;

		var root = new GameObject( false, directional ? "ZFlameCone" : "ZFlameSplash" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = pos,
			WorldRotation = Rotation.Identity
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );

		// Short warm flash light only on meaningful bursts (never on tiny 0.32x flight sparks)
		if ( s >= 0.65f )
		{
			var lightGo = new GameObject( false, "FlameLight" )
			{
				Parent = root,
				NetworkMode = NetworkMode.Never,
				LocalPosition = Vector3.Up * (6f * s)
			};
			lightGo.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			var pl = lightGo.AddComponent<PointLight>();
			pl.Shadows = false;
			pl.Radius = 180f * s;
			pl.Attenuation = 1.6f;
			var col = new Color( 1.0f, 0.56f, 0.16f ) * (3.6f * MathF.Sqrt( s ));
			pl.LightColor = col;
			var decay = lightGo.AddComponent<ZExplosionFlashLight>();
			decay.BaseColor = col;
			decay.Duration = Math.Clamp( life * 0.25f, 0.12f, 0.32f );
			lightGo.Enabled = true;
		}

		// Alpha-blended blazing orange-gold fireball body (visible in bright daylight)
		float bodyMaxLife = Math.Clamp( life * 0.72f, 0.24f, 1.15f );
		var (bodyFx, _) = AddBurstLayer(
			root, "FlameBody", "textures/particles/flame/explosion/explosion_01.vtex", 24,
			lifetime: MakeSeedRange( bodyMaxLife * 0.55f, bodyMaxLife ),
			initialScale: MakeSeedRange( 24f * s, 54f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.35f), (0.25f, 0.95f), (1f, 1.35f) ),
			colorGradient: MakeLifeGradient(
				new Color( 1.0f, 0.92f, 0.58f ),
				new Color( 1.0f, 0.48f, 0.08f ),
				new Color( 0.76f, 0.16f, 0.02f ),
				new Color( 0.16f, 0.10f, 0.08f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.92f), (0.35f, 0.84f), (1f, 0f) ),
			additive: false, lighting: false, brightness: 20.0f, depthFeather: 14f,
			sheetSequence: true, fitToLifetime: true );
		bodyFx.Damping = 3.5f;
		bodyFx.Force = true; bodyFx.ForceDirection = new Vector3( 0f, 0f, 68f ); bodyFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		bodyFx.InitialRoll = MakeSeedRange( 0f, 360f );
		bodyFx.InitialVelocity = directional ? (fwd * (185f * s)) : (Vector3.Up * (40f * s));
		var bEm = bodyFx.GameObject.AddComponent<ParticleSphereEmitter>();
		bEm.Loop = false; bEm.Duration = 0.06f; bEm.Burst = directional ? 12 : 16;
		bEm.Radius = 6f * s; bEm.RadialVelocity = directional ? MakeSeedRange( 35f * s, 110f * s ) : MakeSeedRange( 65f * s, 185f * s );
		bodyFx.GameObject.Enabled = true;

		// Additive flickering flame tongues
		float tongueMaxLife = Math.Clamp( life * 0.62f, 0.20f, 0.95f );
		var (tongueFx, _) = AddBurstLayer(
			root, "FlameTongues", "textures/particles/flame/flame_01_side.vtex", 16,
			lifetime: MakeSeedRange( tongueMaxLife * 0.55f, tongueMaxLife ),
			initialScale: MakeSeedRange( 18f * s, 40f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.5f), (0.35f, 1.0f), (1f, 0.45f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.86f, 0.36f ), new Color( 1.0f, 0.36f, 0.05f ), new Color( 0.65f, 0.08f, 0.01f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.90f), (0.5f, 0.72f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 16.0f, depthFeather: 12f,
			sheetSequence: true, fitToLifetime: true );
		tongueFx.Damping = 2.8f;
		tongueFx.Force = true; tongueFx.ForceDirection = new Vector3( 0f, 0f, 80f ); tongueFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		tongueFx.InitialRoll = MakeSeedRange( -24f, 24f );
		tongueFx.InitialVelocity = directional ? (fwd * (135f * s)) : (Vector3.Up * (28f * s));
		var tEm = tongueFx.GameObject.AddComponent<ParticleSphereEmitter>();
		tEm.Loop = false; tEm.Duration = 0.06f; tEm.Burst = 10;
		tEm.Radius = 6f * s; tEm.RadialVelocity = MakeSeedRange( 35f * s, 115f * s );
		tongueFx.GameObject.Enabled = true;

		// Glowing embers bouncing off nearby surfaces
		var (emFx, _) = AddBurstLayer(
			root, "SplashEmbers", "textures/particles/flame/fire_embers3.vtex", 28,
			lifetime: MakeSeedRange( 0.35f, MathF.Min( life, 1.6f ) ),
			initialScale: MakeSeedRange( 3.0f * s, 6.5f * s ),
			scaleCurve: MakeLifeCurve( (0f, 1f), (0.7f, 0.8f), (1f, 0.1f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.88f, 0.34f ), new Color( 1.0f, 0.38f, 0.05f ) ),
			alphaCurve: MakeLifeCurve( (0f, 1f), (0.7f, 0.75f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 16.0f, depthFeather: 0f );
		emFx.Force = true; emFx.ForceDirection = new Vector3( 0f, 0f, -480f ); emFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		emFx.Collision = true; emFx.CollisionIgnore = MakeCollisionIgnoreTags(); emFx.Bounce = 0.52f; emFx.Friction = 0.35f; emFx.CollisionRadius = 1f;
		emFx.InitialVelocity = directional ? (fwd * (210f * s)) : (Vector3.Up * (90f * s));
		var eEm = emFx.GameObject.AddComponent<ParticleSphereEmitter>();
		eEm.Loop = false; eEm.Duration = 0.06f; eEm.Burst = directional ? 18 : 24;
		eEm.Radius = 5f * s; eEm.RadialVelocity = MakeSeedRange( 85f * s, 260f * s );
		emFx.GameObject.Enabled = true;

		var auto = root.AddComponent<ZAutoDestroy>();
		auto.Lifetime = Math.Clamp( life + 0.35f, 0.55f, 4.5f );
		root.Enabled = true;

		if ( sys is not null )
		{
			sys._fx.Enqueue( root );
			PruneQueue( sys._fx, MaxFx );
		}
	}

	/// <summary>
	/// 100% s&amp;box-core fast-fade smoke/CO2/contrail plume (replaces addons/content smoke.prefab's +500 Z sky-rocket and 2s fade-in).
	/// </summary>
	public static void SpawnSmokePlume( Scene scene, Vector3 pos, Vector3 vel, float scale = 1f, float lifetime = 3.5f, Color? tint = null, bool directional = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		float s = Math.Clamp( float.IsFinite( scale ) ? scale : 1f, 0.15f, 5.0f );
		float life = Math.Clamp( float.IsFinite( lifetime ) ? lifetime : 3.5f, 0.45f, 12.0f );
		var safeVel = IsFiniteVec( vel ) ? (vel.Length > 1200f ? vel.Normal * 1200f : vel) : Vector3.Up * 25f;
		var baseCol = tint ?? new Color( 0.80f, 0.80f, 0.82f, 0.82f );
		float peakAlpha = Math.Clamp( baseCol.a > 0.05f ? baseCol.a : 0.78f, 0.2f, 0.95f );

		var root = new GameObject( false, "ZSmokePlume" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = pos,
			WorldRotation = Rotation.Identity
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );

		string tex = directional ? "textures/particles/smoke/smoke_burst_d.vtex" : "textures/particles/smoke/smoke_loop_d.vtex";
		var (smFx, _) = AddBurstLayer(
			root, "SmokePuff", tex, 16,
			lifetime: MakeSeedRange( life * 0.65f, life ),
			initialScale: MakeSeedRange( (directional ? 18f : 34f) * s, (directional ? 36f : 66f) * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.42f), (0.30f, 1.0f), (1f, 1.48f) ),
			colorGradient: MakeLifeGradient(
				new Color( baseCol.r, baseCol.g, baseCol.b, 1f ),
				new Color( baseCol.r * 0.82f, baseCol.g * 0.82f, baseCol.b * 0.82f, 1f ) ),
			alphaCurve: MakeLifeCurve( (0f, peakAlpha * 0.28f), (0.12f, peakAlpha), (0.62f, peakAlpha * 0.55f), (1f, 0f) ),
			additive: false, lighting: true, brightness: 1.0f, depthFeather: 18f,
			sheetSequence: true, fitToLifetime: directional, seqSpeed: 0.42f,
			camFadeNear: 10f, camFadeFar: 26f );
		smFx.Damping = directional ? 2.8f : 1.6f;
		smFx.ConstantMovement = new ParticleVector3
		{
			X = MakeSeedRange( -8f, 8f ),
			Y = MakeSeedRange( -8f, 8f ),
			Z = safeVel.z < 0f
				? MakeSeedRange( safeVel.z * 0.8f, safeVel.z * 0.2f )
				: (directional ? MakeSeedRange( 10f, 22f ) : MakeSeedRange( 22f, 44f ))
		};
		smFx.InitialRoll = MakeSeedRange( 0f, 360f );
		smFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -22f, 22f ) };
		smFx.InitialVelocity = safeVel;
		var em = smFx.GameObject.AddComponent<ParticleSphereEmitter>();
		em.Loop = false; em.Duration = 0.08f; em.Burst = directional ? 6 : 8;
		em.Radius = 6f * s; em.RadialVelocity = MakeSeedRange( 18f * s, 58f * s );
		smFx.GameObject.Enabled = true;

		var auto = root.AddComponent<ZAutoDestroy>();
		auto.Lifetime = Math.Clamp( life + 0.4f, 0.7f, 13.0f );
		root.Enabled = true;

		if ( sys is not null )
		{
			sys._fx.Enqueue( root );
			PruneQueue( sys._fx, MaxFx );
		}
	}

	/// <summary>
	/// Single persistent low-overdraw core-texture smoke cloud emitter (eliminates 280x screen overdraw from
	/// cloning smoke.prefab every second in ZSmokeCloud; also usable for cyanide vapor or RPG contrails).
	/// Call StopSmokeCloudEmitter() when ending emission so existing particles fade gracefully without popping.
	/// </summary>
	public static GameObject CreateSmokeCloudEmitter(
		Scene scene, GameObject parent, Vector3 localOffset, float scale = 1f,
		Color? tint = null, float rate = 4.5f, float liftZ = 18f, float maxScale = 185f, bool denseBillow = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return null;
		float s = Math.Clamp( float.IsFinite( scale ) ? scale : 1f, 0.2f, 4.0f );
		float safeRate = Math.Clamp( float.IsFinite( rate ) ? rate : 4.5f, 0.5f, 36f );
		float safeLift = Math.Clamp( float.IsFinite( liftZ ) ? liftZ : 18f, -40f, 140f );
		float safeMaxSc = Math.Clamp( float.IsFinite( maxScale ) ? maxScale : 185f, 24f, 340f );
		var baseCol = tint ?? new Color( 0.80f, 0.80f, 0.82f, 0.88f );
		float peakAlpha = Math.Clamp( baseCol.a > 0.05f ? baseCol.a : 0.86f, 0.15f, 0.97f );
		bool hasParent = parent.IsValid() && parent.Scene == scene;
		var safeOff = IsFiniteVec( localOffset ) ? localOffset : Vector3.Zero;

		var root = new GameObject( false, "ZSmokeCloudEmitter" )
		{
			NetworkMode = NetworkMode.Never
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );
		if ( hasParent )
		{
			root.Parent = parent;
			root.LocalPosition = safeOff;
			root.LocalRotation = Rotation.Identity;
		}
		else
		{
			root.WorldPosition = safeOff;
			root.WorldRotation = Rotation.Identity;
		}

		float minSc = MathF.Min( safeMaxSc * 0.52f, 95f ) * s;
		float hiSc = safeMaxSc * s;
		if ( denseBillow )
		{
			var (smFx, _) = AddBurstLayer(
				root, "SmokeVolume", "textures/particles/smoke/smoke_loop_d.vtex", 110,
				lifetime: MakeSeedRange( 10.5f, 14.5f ),
				initialScale: MakeSeedRange( hiSc * 0.68f, hiSc * 1.05f ),
				scaleCurve: MakeLifeCurve( (0f, 0.36f), (0.14f, 0.92f), (0.65f, 1.25f), (1f, 1.40f) ),
				colorGradient: MakeLifeGradient(
					new Color( baseCol.r, baseCol.g, baseCol.b, 1f ),
					new Color( baseCol.r * 0.88f, baseCol.g * 0.88f, baseCol.b * 0.88f, 1f ) ),
				alphaCurve: MakeLifeCurve( (0f, 0f), (0.08f, peakAlpha), (0.78f, peakAlpha * 0.92f), (1f, 0f) ),
				additive: false, lighting: true, brightness: 1.05f, depthFeather: 22f,
				sheetSequence: true, fitToLifetime: false, seqSpeed: 0.28f,
				camFadeNear: 4f, camFadeFar: 18f );
			smFx.Damping = 1.65f;
			smFx.ConstantMovement = new ParticleVector3
			{
				X = MakeSeedRange( -14f, 14f ),
				Y = MakeSeedRange( -14f, 14f ),
				Z = MakeSeedRange( MathF.Max( 1.5f, safeLift * 0.35f ), MathF.Max( 6f, safeLift * 1.25f ) )
			};
			smFx.Collision = true;
			smFx.CollisionIgnore = MakeCollisionIgnoreTags();
			smFx.Bounce = 0.15f;
			smFx.Friction = 0.5f;
			smFx.CollisionRadius = 18f;
			smFx.InitialRoll = MakeSeedRange( 0f, 360f );
			smFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -14f, 14f ) };
			var em = smFx.GameObject.AddComponent<ParticleSphereEmitter>();
			em.Loop = true; em.Duration = 12f; em.Rate = safeRate; em.Burst = 16;
			em.Radius = 24f * s; em.RadialVelocity = MakeSeedRange( 105f * s, 235f * s );
			smFx.GameObject.Enabled = true;

			var (coreFx, _) = AddBurstLayer(
				root, "SmokeCoreJet", "textures/particles/smoke/smoke_burst_d.vtex", 48,
				lifetime: MakeSeedRange( 4.5f, 7.5f ),
				initialScale: MakeSeedRange( 75f * s, 145f * s ),
				scaleCurve: MakeLifeCurve( (0f, 0.25f), (0.25f, 0.95f), (1f, 1.35f) ),
				colorGradient: MakeLifeGradient(
					new Color( baseCol.r, baseCol.g, baseCol.b, 1f ),
					new Color( baseCol.r * 0.90f, baseCol.g * 0.90f, baseCol.b * 0.90f, 1f ) ),
				alphaCurve: MakeLifeCurve( (0f, 0.15f), (0.12f, peakAlpha), (0.70f, peakAlpha * 0.85f), (1f, 0f) ),
				additive: false, lighting: true, brightness: 1.05f, depthFeather: 18f,
				sheetSequence: true, fitToLifetime: false, seqSpeed: 0.36f,
				camFadeNear: 4f, camFadeFar: 16f );
			coreFx.Damping = 2.0f;
			coreFx.ConstantMovement = new ParticleVector3
			{
				X = MakeSeedRange( -6f, 6f ),
				Y = MakeSeedRange( -6f, 6f ),
				Z = MakeSeedRange( 12f, 24f )
			};
			coreFx.InitialRoll = MakeSeedRange( 0f, 360f );
			coreFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -18f, 18f ) };
			var coreEm = coreFx.GameObject.AddComponent<ParticleSphereEmitter>();
			coreEm.Loop = true; coreEm.Duration = 12f; coreEm.Rate = 7.5f; coreEm.Burst = 8;
			coreEm.Radius = 10f * s; coreEm.RadialVelocity = MakeSeedRange( 45f * s, 120f * s );
			coreFx.GameObject.Enabled = true;

			root.Enabled = true;
			return root;
		}

		var (stdFx, _) = AddBurstLayer(
			root, "SmokeVolume", "textures/particles/smoke/smoke_loop_d.vtex", 52,
			lifetime: MakeSeedRange( 8.5f, 11.5f ),
			initialScale: MakeSeedRange( minSc, hiSc ),
			scaleCurve: MakeLifeCurve( (0f, 0.34f), (0.20f, 0.88f), (0.75f, 1.15f), (1f, 1.28f) ),
			colorGradient: MakeLifeGradient(
				new Color( baseCol.r, baseCol.g, baseCol.b, 1f ),
				new Color( baseCol.r * 0.88f, baseCol.g * 0.88f, baseCol.b * 0.88f, 1f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0f), (0.10f, peakAlpha), (0.74f, peakAlpha * 0.78f), (1f, 0f) ),
			additive: false, lighting: true, brightness: 1.0f, depthFeather: 28f,
			sheetSequence: true, fitToLifetime: false, seqSpeed: 0.32f,
			camFadeNear: 18f, camFadeFar: 48f );
		stdFx.Damping = 2.4f;
		stdFx.ConstantMovement = new ParticleVector3
		{
			X = MakeSeedRange( -8f, 8f ),
			Y = MakeSeedRange( -8f, 8f ),
			Z = MakeSeedRange( safeLift * 0.65f, safeLift * 1.25f )
		};
		stdFx.InitialRoll = MakeSeedRange( 0f, 360f );
		stdFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -14f, 14f ) };
		var stdEm = stdFx.GameObject.AddComponent<ParticleSphereEmitter>();
		stdEm.Loop = true; stdEm.Duration = 10f; stdEm.Rate = safeRate; stdEm.Burst = 4;
		stdEm.Radius = 16f * s; stdEm.RadialVelocity = MakeSeedRange( 45f * s, 115f * s );
		stdFx.GameObject.Enabled = true;

		root.Enabled = true;
		return root;
	}

	/// <summary>
	/// Gracefully stops emission on a persistent smoke/fire emitter and detaches it to the Scene root to fade out naturally.
	/// Safe to call during parent teardown/Term(): never detaches to null (which clears GameObject.Scene!) and never adds
	/// components while emitterGo or any ancestor is already being destroyed.
	/// </summary>
	public static void StopSmokeCloudEmitter( GameObject emitterGo, float fadeOutGrace = 12f )
	{
		if ( !emitterGo.IsValid() || emitterGo.IsDestroyed ) return;
		var scene = emitterGo.Scene;
		if ( !scene.IsValid() || scene.IsDestroyed ) return;

		foreach ( var em in emitterGo.GetComponentsInChildren<ParticleEmitter>( true, true ) )
		{
			if ( !em.IsValid() ) continue;
			em.Loop = false;
			em.Rate = 0f;
			em.Burst = 0f;
		}
		foreach ( var pl in emitterGo.GetComponentsInChildren<PointLight>( true, true ) )
		{
			if ( pl.IsValid() ) pl.Enabled = false;
		}

		// Never reparent or add components if any ancestor is mid-Term() (GameObject.Destroy / scene teardown)
		bool parentDying = false;
		for ( var p = emitterGo.Parent; p.IsValid() && p != scene; p = p.Parent )
		{
			if ( p.IsDestroyed )
			{
				parentDying = true;
				break;
			}
		}
		if ( parentDying ) return;

		// In s&box, Scene IS the root GameObject: reparent to `scene` (NEVER `null`, which strips emitterGo.Scene!)
		if ( emitterGo.Parent.IsValid() && emitterGo.Parent != scene )
			emitterGo.SetParent( scene, true );

		if ( !emitterGo.IsValid() || emitterGo.IsDestroyed || emitterGo.Scene != scene ) return;

		var auto = emitterGo.GetComponent<ZAutoDestroy>( true ) ?? emitterGo.AddComponent<ZAutoDestroy>();
		auto.Lifetime = Math.Clamp( float.IsFinite( fadeOutGrace ) ? fadeOutGrace : 12f, 1f, 20f );
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is not null )
		{
			sys._fx.Enqueue( emitterGo );
			PruneQueue( sys._fx, MaxFx );
		}
	}

	/// <summary>
	/// 100% s&amp;box-core persistent fire VFX (ZERO addons/content dependency, ZERO ParticleLightRenderer,
	/// strictly at most 1 non-shadow PointLight, optional 1P camera fade for burning players).
	/// </summary>
	public static GameObject SpawnFireZoneVfx(
		Scene scene, GameObject parent, Vector3 localOffset, float scale = 1f,
		bool enableLight = true, bool firstPersonSafe = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return null;
		float s = Math.Clamp( float.IsFinite( scale ) ? scale : 1f, 0.25f, 3.5f );
		bool hasParent = parent.IsValid() && parent.Scene == scene;
		var safeOff = IsFiniteVec( localOffset ) ? localOffset : Vector3.Zero;

		var root = new GameObject( false, firstPersonSafe ? "ZBurnFireVfx" : "ZFireZoneVfx" )
		{
			NetworkMode = NetworkMode.Never
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );
		if ( hasParent )
		{
			root.Parent = parent;
			root.LocalPosition = safeOff;
			root.LocalRotation = Rotation.Identity;
		}
		else
		{
			root.WorldPosition = safeOff;
			root.WorldRotation = Rotation.Identity;
		}

		float fadeNear = firstPersonSafe ? 24f : 4f;
		float fadeFar = firstPersonSafe ? 56f : 12f;

		// Layer 1: Leaping additive flames
		var (flameFx, _) = AddBurstLayer(
			root, "FireFlames", "textures/particles/flame/flame_01_side.vtex", 44,
			lifetime: MakeSeedRange( 0.65f, 1.10f ),
			initialScale: MakeSeedRange( 18f * s, 34f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.55f), (0.35f, 1.0f), (1f, 0.42f) ),
			colorGradient: MakeLifeGradient(
				new Color( 1.0f, 0.86f, 0.38f ),
				new Color( 1.0f, 0.36f, 0.06f ),
				new Color( 0.72f, 0.10f, 0.01f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0f), (0.18f, 0.95f), (0.75f, 0.72f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 18.0f, depthFeather: 16f,
			sheetSequence: true, fitToLifetime: false, seqSpeed: 0.90f,
			camFadeNear: fadeNear, camFadeFar: fadeFar );
		flameFx.Force = true; flameFx.ForceDirection = new Vector3( 0f, 0f, 48f ); flameFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		flameFx.ConstantMovement = new ParticleVector3 { X = 0f, Y = 0f, Z = 14f };
		flameFx.InitialRoll = MakeSeedRange( -12f, 12f );
		flameFx.GameObject.LocalPosition = Vector3.Up * (6f * s);
		var flEm = flameFx.GameObject.AddComponent<ParticleSphereEmitter>();
		flEm.Loop = true; flEm.Duration = 10f; flEm.Rate = 18f; flEm.Burst = 5; flEm.Radius = 9f * s;
		flameFx.GameObject.Enabled = true;

		// Layer 2: Hot base flicker core
		var (coreFx, _) = AddBurstLayer(
			root, "FireCore", "textures/particles/flame/flame_01_above.vtex", 18,
			lifetime: MakeSeedRange( 0.55f, 0.90f ),
			initialScale: MakeSeedRange( 14f * s, 24f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.65f), (0.4f, 1.0f), (1f, 0.4f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.92f, 0.56f ), new Color( 1.0f, 0.42f, 0.06f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0f), (0.22f, 0.85f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 14.0f, depthFeather: 12f,
			sheetSequence: true, fitToLifetime: false, seqSpeed: 0.80f,
			camFadeNear: fadeNear + 2f, camFadeFar: fadeFar + 2f );
		coreFx.InitialRoll = MakeSeedRange( 0f, 360f );
		coreFx.GameObject.LocalPosition = Vector3.Up * (3f * s);
		var coEm = coreFx.GameObject.AddComponent<ParticleSphereEmitter>();
		coEm.Loop = true; coEm.Duration = 10f; coEm.Rate = 8f; coEm.Burst = 3; coEm.Radius = 5f * s;
		coreFx.GameObject.Enabled = true;

		// Layer 3: Rising glowing sparks/embers
		var (emFx, _) = AddBurstLayer(
			root, "FireEmbers", "textures/particles/flame/fire_embers3.vtex", 20,
			lifetime: MakeSeedRange( 0.9f, 1.8f ),
			initialScale: MakeSeedRange( 2.5f * s, 5.5f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.85f), (0.5f, 1.0f), (1f, 0.1f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.84f, 0.30f ), new Color( 1.0f, 0.34f, 0.04f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0.95f), (0.7f, 0.72f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 16.0f, depthFeather: 0f,
			camFadeNear: firstPersonSafe ? 20f : 2f, camFadeFar: firstPersonSafe ? 48f : 8f );
		emFx.Damping = 1.2f;
		emFx.ConstantMovement = new ParticleVector3 { X = MakeSeedRange( -16f, 16f ), Y = MakeSeedRange( -16f, 16f ), Z = MakeSeedRange( 36f, 72f ) };
		emFx.InitialRoll = MakeSeedRange( 0f, 360f );
		var emEm = emFx.GameObject.AddComponent<ParticleSphereEmitter>();
		emEm.Loop = true; emEm.Duration = 10f; emEm.Rate = 6f; emEm.Radius = 10f * s;
		emFx.GameObject.Enabled = true;

		// Layer 4: Subtle dark smoke wisps above ground fire (omitted in 1P burning so player vision stays clear)
		if ( !firstPersonSafe )
		{
			var (smFx, _) = AddBurstLayer(
				root, "FireSmoke", "textures/particles/smoke/smoke_loop_d.vtex", 14,
				lifetime: MakeSeedRange( 2.0f, 3.6f ),
				initialScale: MakeSeedRange( 24f * s, 46f * s ),
				scaleCurve: MakeLifeCurve( (0f, 0.45f), (0.4f, 1.0f), (1f, 1.45f) ),
				colorGradient: MakeLifeGradient( new Color( 0.20f, 0.17f, 0.15f ), new Color( 0.14f, 0.14f, 0.15f ) ),
				alphaCurve: MakeLifeCurve( (0f, 0f), (0.25f, 0.42f), (1f, 0f) ),
				additive: false, lighting: true, brightness: 1.0f, depthFeather: 20f,
				sheetSequence: true, fitToLifetime: false, seqSpeed: 0.45f,
				camFadeNear: 8f, camFadeFar: 22f );
			smFx.Damping = 1.4f;
			smFx.ConstantMovement = new ParticleVector3 { X = MakeSeedRange( -8f, 8f ), Y = MakeSeedRange( -8f, 8f ), Z = MakeSeedRange( 42f, 72f ) };
			smFx.InitialRoll = MakeSeedRange( 0f, 360f );
			smFx.GameObject.LocalPosition = Vector3.Up * (14f * s);
			var smEm = smFx.GameObject.AddComponent<ParticleSphereEmitter>();
			smEm.Loop = true; smEm.Duration = 10f; smEm.Rate = 3f; smEm.Radius = 8f * s;
			smFx.GameObject.Enabled = true;
		}

		// Optional SINGLE non-shadow warm PointLight (replaces fire.prefab's 5x ParticleLightRenderer!)
		if ( enableLight )
		{
			var lightGo = new GameObject( false, "FireLight" )
			{
				Parent = root,
				NetworkMode = NetworkMode.Never,
				LocalPosition = Vector3.Up * (14f * s)
			};
			lightGo.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			var pl = lightGo.AddComponent<PointLight>();
			pl.Shadows = false;
			pl.Radius = 155f * s;
			pl.Attenuation = 1.6f;
			pl.LightColor = new Color( 1.0f, 0.56f, 0.18f ) * 2.2f;
			lightGo.Enabled = true;
		}

		root.Enabled = true;
		return root;
	}

	/// <summary>
	/// Lightweight 100% s&amp;box-core flame VFX for held/tossed burning matchsticks (strictly Shadows = false).
	/// </summary>
	public static GameObject SpawnMatchFlameVfx(
		Scene scene, GameObject parent, Vector3 localOffset,
		bool enableLight = true, float lightRadius = 110f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return null;
		bool hasParent = parent.IsValid() && parent.Scene == scene;
		var safeOff = IsFiniteVec( localOffset ) ? localOffset : Vector3.Zero;

		var root = new GameObject( false, "ZMatchFlameVfx" )
		{
			NetworkMode = NetworkMode.Never
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );
		if ( hasParent )
		{
			root.Parent = parent;
			root.LocalPosition = safeOff;
			root.LocalRotation = Rotation.Identity;
		}
		else
		{
			root.WorldPosition = safeOff;
			root.WorldRotation = Rotation.Identity;
		}

		// Layer 1: Tiny flickering outer flame
		var (flameFx, _) = AddBurstLayer(
			root, "MatchFlame", "textures/particles/flame/flame_01_side.vtex", 10,
			lifetime: MakeSeedRange( 0.16f, 0.28f ),
			initialScale: MakeSeedRange( 1.4f, 2.4f ),
			scaleCurve: MakeLifeCurve( (0f, 0.65f), (0.35f, 1.0f), (1f, 0.25f) ),
			colorGradient: MakeLifeGradient(
				new Color( 1.0f, 0.90f, 0.45f ),
				new Color( 1.0f, 0.48f, 0.10f ),
				new Color( 0.85f, 0.18f, 0.02f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0f), (0.20f, 0.95f), (0.75f, 0.75f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 16.0f, depthFeather: 2f,
			sheetSequence: true, fitToLifetime: false, seqSpeed: 1.0f,
			camFadeNear: 2f, camFadeFar: 6f );
		flameFx.ConstantMovement = new ParticleVector3 { X = 0f, Y = 0f, Z = 10f };
		flameFx.InitialRoll = MakeSeedRange( -12f, 12f );
		var flEm = flameFx.GameObject.AddComponent<ParticleSphereEmitter>();
		flEm.Loop = true; flEm.Duration = 10f; flEm.Rate = 22f; flEm.Burst = 2; flEm.Radius = 0.25f;
		flameFx.GameObject.Enabled = true;

		// Layer 2: Hot bright yellow-white core
		var (coreFx, _) = AddBurstLayer(
			root, "MatchCore", "textures/particles/flame/flame_01_above.vtex", 6,
			lifetime: MakeSeedRange( 0.14f, 0.22f ),
			initialScale: MakeSeedRange( 0.9f, 1.5f ),
			scaleCurve: MakeLifeCurve( (0f, 0.70f), (0.4f, 1.0f), (1f, 0.2f) ),
			colorGradient: MakeLifeGradient( new Color( 1.0f, 0.96f, 0.72f ), new Color( 1.0f, 0.56f, 0.12f ) ),
			alphaCurve: MakeLifeCurve( (0f, 0f), (0.22f, 0.92f), (1f, 0f) ),
			additive: true, lighting: false, brightness: 18.0f, depthFeather: 1f,
			sheetSequence: true, fitToLifetime: false, seqSpeed: 0.9f,
			camFadeNear: 2f, camFadeFar: 6f );
		coreFx.InitialRoll = MakeSeedRange( 0f, 360f );
		var coEm = coreFx.GameObject.AddComponent<ParticleSphereEmitter>();
		coEm.Loop = true; coEm.Duration = 10f; coEm.Rate = 14f; coEm.Burst = 1; coEm.Radius = 0.15f;
		coreFx.GameObject.Enabled = true;

		if ( enableLight )
		{
			var lightGo = new GameObject( false, "MatchLight" )
			{
				Parent = root,
				NetworkMode = NetworkMode.Never,
				LocalPosition = Vector3.Up * 1.2f
			};
			lightGo.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			var pl = lightGo.AddComponent<PointLight>();
			pl.Shadows = false;
			pl.Radius = Math.Clamp( float.IsFinite( lightRadius ) ? lightRadius : 110f, 40f, 260f );
			pl.Attenuation = 1.6f;
			pl.LightColor = new Color( 1.0f, 0.58f, 0.18f ) * 1.6f;
			lightGo.Enabled = true;
		}

		root.Enabled = true;
		return root;
	}

	/// <summary>
	/// 100% s&amp;box-core colored impact puff + flakes (snowball white snow burst, bugbait green mist, CO2 spray).
	/// </summary>
	public static void SpawnPuffVfx( Scene scene, Vector3 pos, Vector3 normal, Color tint, float scale = 1f, float lifetime = 1.2f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		float s = Math.Clamp( float.IsFinite( scale ) ? scale : 1f, 0.2f, 4.0f );
		float life = Math.Clamp( float.IsFinite( lifetime ) ? lifetime : 1.2f, 0.25f, 4.0f );
		var n = IsFiniteVec( normal ) && normal.LengthSquared > 0.0001f ? normal.Normal : Vector3.Up;
		float peakAlpha = Math.Clamp( tint.a > 0.05f ? tint.a : 0.80f, 0.25f, 0.96f );
		var rgb = new Color( tint.r, tint.g, tint.b, 1f );

		var root = new GameObject( false, "ZPuffVfx" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = pos,
			WorldRotation = Rotation.Identity
		};
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		root.Tags.Add( "effect" );

		var (cloudFx, _) = AddBurstLayer(
			root, "PuffCloud", "textures/particles/smoke/smoke_burst_d.vtex", 14,
			lifetime: MakeSeedRange( life * 0.55f, life ),
			initialScale: MakeSeedRange( 18f * s, 36f * s ),
			scaleCurve: MakeLifeCurve( (0f, 0.40f), (0.30f, 1.0f), (1f, 1.38f) ),
			colorGradient: MakeLifeGradient( rgb, rgb * 0.82f ),
			alphaCurve: MakeLifeCurve( (0f, peakAlpha * 0.30f), (0.14f, peakAlpha), (0.65f, peakAlpha * 0.48f), (1f, 0f) ),
			additive: false, lighting: true, brightness: 1.0f, depthFeather: 14f,
			sheetSequence: true, fitToLifetime: true, camFadeNear: 6f, camFadeFar: 18f );
		cloudFx.Damping = 3.2f;
		cloudFx.InitialRoll = MakeSeedRange( 0f, 360f );
		cloudFx.InitialVelocity = n * (55f * s);
		var cEm = cloudFx.GameObject.AddComponent<ParticleSphereEmitter>();
		cEm.Loop = false; cEm.Duration = 0.05f; cEm.Burst = 8;
		cEm.Radius = 4f * s; cEm.RadialVelocity = MakeSeedRange( 35f * s, 110f * s );
		cloudFx.GameObject.Enabled = true;

		var (flakeFx, _) = AddBurstLayer(
			root, "PuffFlakes", "textures/particles/flame/fleck_ash1.vtex", 20,
			lifetime: MakeSeedRange( life * 0.45f, life * 0.95f ),
			initialScale: MakeSeedRange( 2.4f * s, 6.2f * s ),
			scaleCurve: MakeLifeCurve( (0f, 1f), (0.8f, 0.85f), (1f, 0.15f) ),
			colorGradient: MakeLifeGradient( rgb, rgb * 0.78f ),
			alphaCurve: MakeLifeCurve( (0f, 0.95f), (0.75f, 0.80f), (1f, 0f) ),
			additive: false, lighting: true, brightness: 1.0f, depthFeather: 0f );
		flakeFx.Force = true; flakeFx.ForceDirection = new Vector3( 0f, 0f, -540f ); flakeFx.ForceSpace = ParticleEffect.SimulationSpace.World;
		flakeFx.Collision = true; flakeFx.CollisionIgnore = MakeCollisionIgnoreTags(); flakeFx.Bounce = 0.25f; flakeFx.Friction = 0.7f; flakeFx.CollisionRadius = 1f;
		flakeFx.InitialRoll = MakeSeedRange( 0f, 360f );
		flakeFx.AngularVelocity = new ParticleVector3 { X = 0f, Y = 0f, Z = MakeSeedRange( -260f, 260f ) };
		flakeFx.InitialVelocity = n * (90f * s) + Vector3.Up * (40f * s);
		var fEm = flakeFx.GameObject.AddComponent<ParticleSphereEmitter>();
		fEm.Loop = false; fEm.Duration = 0.05f; fEm.Burst = 14;
		fEm.Radius = 3f * s; fEm.RadialVelocity = MakeSeedRange( 65f * s, 210f * s );
		flakeFx.GameObject.Enabled = true;

		var auto = root.AddComponent<ZAutoDestroy>();
		auto.Lifetime = Math.Clamp( life + 0.3f, 0.5f, 4.5f );
		root.Enabled = true;

		if ( sys is not null )
		{
			sys._fx.Enqueue( root );
			PruneQueue( sys._fx, MaxFx );
		}
	}

	public static void SpawnPrefabFx( Scene scene, string prefabPath, Vector3 pos, Rotation rot, float lifetime = 3f, float scale = 1f, GameObject parent = null )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || string.IsNullOrEmpty( prefabPath ) || !IsFiniteVec( pos ) ) return;

		float clampedScale = float.IsFinite( scale ) ? Math.Clamp( scale, 0.05f, 8f ) : 1f;
		float clampedLife = float.IsFinite( lifetime ) ? Math.Max( lifetime, 0.05f ) : 3f;

		// Auto-route legacy & addons/content particle prefabs to standalone 100% s&box-core procedural VFX
		if ( string.Equals( prefabPath, ZModels.FxExplosion, StringComparison.OrdinalIgnoreCase ) )
		{
			SpawnExplosionVfx( scene, pos, Vector3.Zero, 260f * clampedScale, ignite: false, underwater: false );
			return;
		}
		if ( string.Equals( prefabPath, ZModels.FxSparks, StringComparison.OrdinalIgnoreCase )
			|| string.Equals( prefabPath, ZModels.FxSparksHeavy, StringComparison.OrdinalIgnoreCase ) )
		{
			bool heavy = string.Equals( prefabPath, ZModels.FxSparksHeavy, StringComparison.OrdinalIgnoreCase );
			SpawnSparkBurst( scene, pos, rot, clampedScale, heavy: heavy, lifetime: Math.Clamp( clampedLife, 0.45f, 2.5f ) );
			return;
		}
		if ( string.Equals( prefabPath, ZModels.FxFlameBurst, StringComparison.OrdinalIgnoreCase ) )
		{
			bool dirJet = rot.Forward.DistanceSquared( Vector3.Forward ) > 0.001f || rot.Up.DistanceSquared( Vector3.Up ) > 0.001f;
			SpawnFlameSplash( scene, pos, rot, clampedScale, Math.Clamp( clampedLife, 0.35f, 3.0f ), directional: dirJet );
			return;
		}
		if ( string.Equals( prefabPath, ZModels.FxSmoke, StringComparison.OrdinalIgnoreCase ) )
		{
			bool dirJet = rot.Forward.DistanceSquared( Vector3.Forward ) > 0.001f || rot.Up.DistanceSquared( Vector3.Up ) > 0.001f;
			var vel = dirJet ? (rot.Forward * 80f) : (Vector3.Up * 26f);
			SpawnSmokePlume( scene, pos, vel, clampedScale, Math.Clamp( clampedLife, 0.7f, 6.0f ), tint: null, directional: dirJet );
			return;
		}
		if ( string.Equals( prefabPath, ZModels.FxFire, StringComparison.OrdinalIgnoreCase ) )
		{
			bool canParent = ShouldParentTo( parent, scene );
			var fireGo = SpawnFireZoneVfx( scene, canParent ? parent : null, canParent ? parent.WorldTransform.PointToLocal( pos ) : pos, clampedScale, enableLight: true, firstPersonSafe: false );
			if ( fireGo.IsValid() )
			{
				var fAuto = fireGo.AddComponent<ZAutoDestroy>();
				fAuto.Lifetime = clampedLife;
				var fSys = scene.GetSystem<ZBloodSystem>();
				if ( fSys is not null ) { fSys._fx.Enqueue( fireGo ); PruneQueue( fSys._fx, MaxFx ); }
			}
			return;
		}

		var sys = scene.GetSystem<ZBloodSystem>();
		var prefab = ResourceLibrary.Get<PrefabFile>( prefabPath );
		if ( prefab is null ) return;

		// Clone disabled first so RadiusDamage, PointLight shadows, ParticleLightRenderer leaks,
		// unwanted prefab sounds, and premature 1s TemporaryEffect auto-destroy are stripped BEFORE OnEnabled fires.
		var go = GameObject.Clone( prefab, new CloneConfig
		{
			Transform = new Transform( pos, rot, clampedScale ),
			StartEnabled = false
		} );
		if ( !go.IsValid() ) return;

		foreach ( var rd in go.GetComponentsInChildren<RadiusDamage>( true, true ).ToArray() )
		{
			if ( rd.IsValid() ) rd.Destroy();
		}
		foreach ( var pl in go.GetComponentsInChildren<PointLight>( true, true ) )
		{
			if ( pl.IsValid() ) pl.Shadows = false;
		}
		// Strip ParticleLightRenderer on metal_bullet / default_muzzleflash / fire prefabs (prevents 8x dynamic GPU light leaks)
		foreach ( var plr in go.GetComponentsInChildren<ParticleLightRenderer>( true, true ).ToArray() )
		{
			if ( plr.IsValid() ) plr.Destroy();
		}
		// Unconditionally strip prefab TemporaryEffect(1s) — ZAutoDestroy owns the exact lifetime for impacts & decals
		foreach ( var te in go.GetComponentsInChildren<global::TemporaryEffect>( true, true ).ToArray() )
		{
			if ( te.IsValid() ) te.Destroy();
		}
		// Ensure bullet-hole & scorch decal prefabs (e.g. wood_bullet-decal Depth=4) project cleanly across collider offsets
		foreach ( var dec in go.GetComponentsInChildren<Decal>( true, true ) )
		{
			if ( dec.IsValid() ) dec.Depth = MathF.Max( dec.Depth, 8f );
		}
		// Never cast dynamic shadows from temporary impact/debris/particle FX prefabs
		foreach ( var mrFx in go.GetComponentsInChildren<ModelRenderer>( true, true ) )
		{
			if ( mrFx.IsValid() ) mrFx.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		foreach ( var psr in go.GetComponentsInChildren<ParticleSpriteRenderer>( true, true ) )
		{
			if ( psr.IsValid() ) psr.Shadows = false;
		}
		if ( prefabPath.Contains( "explosion", StringComparison.OrdinalIgnoreCase )
			|| prefabPath.Contains( "splash_large", StringComparison.OrdinalIgnoreCase ) )
		{
			foreach ( var sb in go.GetComponentsInChildren<SoundBoxComponent>( true, true ).ToArray() )
			{
				if ( sb.IsValid() ) sb.Destroy();
			}
			foreach ( var sp in go.GetComponentsInChildren<SoundPointComponent>( true, true ).ToArray() )
			{
				if ( sp.IsValid() ) sp.Destroy();
			}
		}

		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.Tags.Add( "effect" );

		if ( ShouldParentTo( parent, scene ) )
			go.SetParent( parent, true );

		bool longLived = clampedLife > 10f && sys is not null;
		if ( !longLived )
		{
			var life = go.AddComponent<ZAutoDestroy>();
			life.Lifetime = clampedLife;
		}

		go.Enabled = true;

		if ( sys is not null )
		{
			// Keep long-lived bullet-hole/scorch decals in the centralized timed queue (zero per-decal ZAutoDestroy ticks!)
			if ( longLived )
			{
				float now = Time.Now;
				sys._impactDecals.Enqueue( (go, now + clampedLife) );
				PruneTimedQueue( sys._impactDecals, MaxImpactDecals, now );
			}
			else
			{
				sys._fx.Enqueue( go );
				PruneQueue( sys._fx, MaxFx );
			}
		}
	}

	public void ClearAll()
	{
		while ( _decals.Count > 0 ) { var d = _decals.Dequeue(); if ( d.Go.IsValid() ) d.Go.Destroy(); }
		while ( _impactDecals.Count > 0 ) { var d = _impactDecals.Dequeue(); if ( d.Go.IsValid() ) d.Go.Destroy(); }
		while ( _fx.Count > 0 ) { var f = _fx.Dequeue(); if ( f.IsValid() ) f.Destroy(); }
		while ( _chunks.Count > 0 ) { var c = _chunks.Dequeue(); if ( c.IsValid() ) c.Destroy(); }

		if ( _dropFx.IsValid() ) _dropFx.Clear();
		if ( _goreDropFx.IsValid() ) _goreDropFx.Clear();
		if ( _gasDropFx.IsValid() ) _gasDropFx.Clear();
		if ( _smokeFx.IsValid() ) _smokeFx.Clear();
		if ( _bloodCloudFx.IsValid() ) _bloodCloudFx.Clear();
		if ( _bloodSprayFx.IsValid() ) _bloodSprayFx.Clear();
		if ( _tracerFx.IsValid() ) _tracerFx.Clear();
		if ( _sparkFx.IsValid() ) _sparkFx.Clear();
		if ( _footprintFx.IsValid() ) _footprintFx.Clear();

		_drops.Clear();
		_clouds.Clear();
		_squirts.Clear();
		_tracers.Clear();
		_bulletDrops.Clear();
		_gasNodes.Clear();
		_footprints.Clear();
		_decalCounts.Clear();
		_gasDecalCounts.Clear();
		_bloodAccum = 0f;
		_gasTickAccum = 0f;
		_nextDripSfx = 0f;
		_footprintDrawDistSqr = FootprintDistStandSqr;
	}
}

public sealed class ZGoreChunk : Component, Component.ICollisionListener
{
	private static readonly string[] SquishyImpactRelPaths =
	[
		"physics/flesh/flesh_squishy_impact_hard1.wav",
		"physics/flesh/flesh_squishy_impact_hard2.wav",
		"physics/flesh/flesh_squishy_impact_hard3.wav",
		"physics/flesh/flesh_squishy_impact_hard4.wav"
	];

	private static bool _preloaded;
	private float _nextSplat;
	private int _splats;
	private float _bornAt;
	private float _lifetime = 60f;
	private float _baseScale = 1f;
	private bool _shrinkInit;
	private bool _physicsFrozen;
	private float _lowVelAccum;
	private float _nextTickAt;
	private Rigidbody _rb;
	private SphereCollider _col;

	internal void InitShrink( float baseScale, float lifetime )
	{
		_baseScale = MathF.Max( baseScale, 0.05f );
		_lifetime = MathF.Max( lifetime, 16f );
		_bornAt = Time.Now;
		_shrinkInit = true;
		_rb = GetComponent<Rigidbody>();
		_col = GetComponent<SphereCollider>();
	}

	internal void UpdateBaseScale( float newBaseScale )
	{
		_baseScale = MathF.Max( newBaseScale, 0.05f );
		ApplyShrinkScale();
	}

	private void ApplyShrinkScale()
	{
		if ( !_shrinkInit || !GameObject.IsValid() ) return;
		float age = Time.Now - _bornAt;
		float shrinkStart = _lifetime - 15f;
		if ( age <= shrinkStart )
		{
			GameObject.WorldScale = _baseScale;
		}
		else
		{
			float t = Math.Clamp( (age - shrinkStart) / 15f, 0f, 1f );
			GameObject.WorldScale = MathX.Lerp( _baseScale, 0.02f, t );
		}
	}

	protected override void OnUpdate()
	{
		if ( !_shrinkInit ) return;
		float now = Time.Now;
		if ( now < _nextTickAt ) return;
		float age = now - _bornAt;

		// Freeze settled gore chunk rigidbody/collider after settling (stops physics simulation of 24+ resting meat chunks!)
		if ( !_physicsFrozen )
		{
			if ( !_rb.IsValid() ) _rb = GetComponent<Rigidbody>();
			if ( !_col.IsValid() ) _col = GetComponent<SphereCollider>();
			bool still = !_rb.IsValid() || (_rb.Velocity.LengthSquared < 25f && _rb.AngularVelocity.LengthSquared < 2f);
			if ( still ) _lowVelAccum += 0.25f;
			else _lowVelAccum = 0f;

			if ( _lowVelAccum >= 1.0f || age >= 4.5f )
			{
				_physicsFrozen = true;
				if ( _rb.IsValid() ) _rb.Enabled = false;
				if ( _col.IsValid() ) _col.Enabled = false;
			}
		}

		if ( age > _lifetime - 15f )
		{
			ApplyShrinkScale();
			_nextTickAt = now + 0.066f; // 15 Hz smooth shrink
		}
		else
		{
			_nextTickAt = now + (_physicsFrozen ? 0.5f : 0.25f);
		}
	}

	internal static void EnsureImpactSoundsPreloaded()
	{
		if ( _preloaded || Application.IsDedicatedServer ) return;
		_preloaded = true;
		foreach ( var rel in SquishyImpactRelPaths )
		{
			ZGModContent.PreloadSound( $"mount://gmod/sound/{rel}.vsnd" );
			ZGModContent.PreloadSound( $"mount://hl2/sound/{rel}.vsnd" );
		}
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( Application.IsDedicatedServer || !Scene.IsValid() ) return;
		if ( _splats >= 3 || Time.Now < _nextSplat ) return;
		if ( MathF.Abs( collision.Contact.NormalSpeed ) < 25f ) return;

		_nextSplat = Time.Now + 0.2f; // Exact headgib/init_sv.lua:50 DeltaTime >= 0.2
		_splats++;

		// Guarantee decal normal points outward from struck surface toward chunk center
		var n = collision.Contact.Normal.LengthSquared > 0.0001f ? collision.Contact.Normal.Normal : Vector3.Up;
		var toChunk = WorldPosition - collision.Contact.Point;
		if ( toChunk.LengthSquared > 0.0001f && Vector3.Dot( n, toChunk ) < 0f )
			n = -n;
		ZBloodSystem.SpawnBloodDecal( Scene, collision.Contact.Point, n, Game.Random.Float( 8.5f, 13f ), new Color( 0.85f, 0.020f, 0.018f, 0.94f ), parent: collision.Other.GameObject );

		// Exact headgib/init_sv.lua:51 physics/flesh/flesh_squishy_impact_hard1..4.wav
		EnsureImpactSoundsPreloaded();
		string pick = Game.Random.FromArray( SquishyImpactRelPaths );
		float pitch = Game.Random.Float( 0.92f, 1.08f );
		bool played = ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/{pick}.vsnd", collision.Contact.Point, 0.65f, pitch, 1400f )
			|| ZGModContent.TryPlayMountedSound( $"mount://hl2/sound/{pick}.vsnd", collision.Contact.Point, 0.65f, pitch, 1400f );
		if ( !played )
			ZGModContent.PlayRandomMountedSound( ZGModAssets.BloodDrips, collision.Contact.Point, 0.35f, Game.Random.Float( 0.75f, 1.05f ), 1100f );
	}
}

/// <summary>
/// Flammable container leak &amp; fire-trail component (lua/homigrad/liquidystuff/sh_liquidystuff.lua).
/// Attach to explosive barrels / gascans; bullets punch up to 5 leak holes draining fuel onto the floor.
/// </summary>
public sealed class ZGasLeak : Component
{
	public static readonly HashSet<ZGasLeak> All = new();

	[Sync( SyncFlags.FromHost )] public float Volume { get; set; } = 35f;
	[Sync( SyncFlags.FromHost )] public bool IsLeaking { get; set; }
	[Sync( SyncFlags.FromHost )] public string SyncedHoles { get; set; } = "";

	public bool HasActiveHoles => _holes.Count > 0;

	private readonly List<(Vector3 LocalPos, Vector3 LocalDir)> _holes = new();
	private string _appliedSyncedHoles = "";
	private BBox _localBounds = new( new Vector3( -14f, -14f, 0f ), new Vector3( 14f, 14f, 44f ) );
	private float _maxVolume = 44f;
	private bool _boundsReady;
	private bool _volumeInitialized;
	private float _nextTick;
	private float _nextNode;
	private float _nextCookOff;
	private float _nextSlosh;
	private Vector3 _lastVel;
	private bool _hasLastVel;
	private Rigidbody _rbCached;
	private bool _rbChecked;
	private SoundHandle _leakLoopHandle;
	private static bool _gasSoundsPreloaded;

	private static void EnsureGasSoundsPreloaded()
	{
		if ( _gasSoundsPreloaded || Application.IsDedicatedServer ) return;
		_gasSoundsPreloaded = true;
		ZGModContent.PreloadSound( "mount://hl2/sound/ambient/water/leak_1.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/ambient/water/leak_1.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://hl2/sound/player/footsteps/wade3.wav.vsnd" );
		ZGModContent.PreloadSound( "mount://gmod/sound/player/footsteps/wade3.wav.vsnd" );
	}

	protected override void OnAwake()
	{
		EnsureBounds();
	}

	protected override void OnEnabled()
	{
		All.Add( this );
	}

	protected override void OnDisabled()
	{
		All.Remove( this );
		StopLeakLoop( 0f );
	}

	protected override void OnDestroy()
	{
		All.Remove( this );
		StopLeakLoop( 0f );
	}

	private void EnsureBounds()
	{
		if ( _boundsReady ) return;
		var mr = GetComponent<ModelRenderer>( true );
		if ( mr.IsValid() && mr.Model is not null )
		{
			var b = mr.Model.Bounds;
			if ( b.Size.z > 2f )
			{
				_localBounds = b;
				_maxVolume = Math.Clamp( b.Size.z, 12f, 96f );
				_boundsReady = true;
			}
		}
		if ( Networking.IsHost && !_volumeInitialized )
		{
			_volumeInitialized = true;
			// Exact sh_liquidystuff.lua:45 — barrels initialize filled to 80% of container height
			Volume = _maxVolume * 0.8f;
		}
	}

	public Vector3 GetWorldCenter()
	{
		EnsureBounds();
		return WorldTransform.PointToWorld( _localBounds.Center );
	}

	internal bool TryConsumeCookOffTick()
	{
		if ( Time.Now < _nextCookOff ) return false;
		_nextCookOff = Time.Now + 0.85f;
		return true;
	}

	public void PunchHole( Vector3 worldPos, Vector3 worldNormal )
	{
		if ( !Networking.IsHost ) return;
		EnsureBounds();
		if ( _holes.Count >= 5 || Volume <= 0.5f ) return;
		var lp = WorldTransform.PointToLocal( worldPos );
		var ld = WorldTransform.NormalToLocal( worldNormal );
		if ( ld.LengthSquared < 0.0001f ) ld = Vector3.Forward;
		else ld = ld.Normal;
		_holes.Add( (lp, ld) );
		SyncedHoles = SerializeHoles();
		_appliedSyncedHoles = SyncedHoles;
		AddHoleRpc( lp, ld );
	}

	[Rpc.Broadcast]
	private void AddHoleRpc( Vector3 localPos, Vector3 localDir )
	{
		if ( Networking.IsHost ) return;
		if ( _holes.Count >= 5 ) return;
		for ( int i = 0; i < _holes.Count; i++ )
			if ( _holes[i].LocalPos.DistanceSquared( localPos ) < 0.25f ) return;
		_holes.Add( (localPos, localDir) );
	}

	[Rpc.Broadcast]
	private void PlaySloshRpc( Vector3 pos, float pitch )
	{
		if ( Application.IsDedicatedServer ) return;
		EnsureGasSoundsPreloaded();
		if ( !ZGModContent.TryPlayMountedSound( "mount://hl2/sound/player/footsteps/wade3.wav.vsnd", pos, 0.55f, pitch, 1000f ) )
			ZGModContent.TryPlayMountedSound( "mount://gmod/sound/player/footsteps/wade3.wav.vsnd", pos, 0.55f, pitch, 1000f );
	}

	private string SerializeHoles()
	{
		if ( _holes.Count == 0 ) return "";
		var inv = System.Globalization.CultureInfo.InvariantCulture;
		var parts = new string[_holes.Count];
		for ( int i = 0; i < _holes.Count; i++ )
		{
			var (p, d) = _holes[i];
			parts[i] = string.Create( inv, $"{p.x:F2},{p.y:F2},{p.z:F2},{d.x:F3},{d.y:F3},{d.z:F3}" );
		}
		return string.Join( ";", parts );
	}

	private void SyncHolesFromString()
	{
		if ( _appliedSyncedHoles == SyncedHoles ) return;
		_appliedSyncedHoles = SyncedHoles ?? "";
		_holes.Clear();
		if ( string.IsNullOrEmpty( _appliedSyncedHoles ) ) return;
		var inv = System.Globalization.CultureInfo.InvariantCulture;
		foreach ( var entry in _appliedSyncedHoles.Split( ';', StringSplitOptions.RemoveEmptyEntries ) )
		{
			if ( _holes.Count >= 5 ) break;
			var f = entry.Split( ',' );
			if ( f.Length != 6 ) continue;
			if ( float.TryParse( f[0], System.Globalization.NumberStyles.Float, inv, out float px )
				&& float.TryParse( f[1], System.Globalization.NumberStyles.Float, inv, out float py )
				&& float.TryParse( f[2], System.Globalization.NumberStyles.Float, inv, out float pz )
				&& float.TryParse( f[3], System.Globalization.NumberStyles.Float, inv, out float dx )
				&& float.TryParse( f[4], System.Globalization.NumberStyles.Float, inv, out float dy )
				&& float.TryParse( f[5], System.Globalization.NumberStyles.Float, inv, out float dz ) )
			{
				_holes.Add( (new Vector3( px, py, pz ), new Vector3( dx, dy, dz )) );
			}
		}
	}

	private float ComputeFluidWorldZ( Vector3 barrelVel )
	{
		EnsureBounds();
		var mn = _localBounds.Mins;
		var mx = _localBounds.Maxs;
		var tx = WorldTransform;

		// Transform all 8 local OBB corners to get exact world vertical span even when tilted/sideways/inverted
		float minZ = float.MaxValue;
		float maxZ = float.MinValue;
		for ( int c = 0; c < 8; c++ )
		{
			var corner = new Vector3(
				(c & 1) == 0 ? mn.x : mx.x,
				(c & 2) == 0 ? mn.y : mx.y,
				(c & 4) == 0 ? mn.z : mx.z );
			float wz = tx.PointToWorld( corner ).z;
			if ( wz < minZ ) minZ = wz;
			if ( wz > maxZ ) maxZ = wz;
		}
		float spanZ = MathF.Max( maxZ - minZ, 6f );
		float fillFrac = Math.Clamp( Volume / MathF.Max( _maxVolume, 1f ), 0f, 1f );
		return minZ + spanZ * fillFrac + barrelVel.z * 0.125f;
	}

	private void UpdateLeakLoopSound( bool shouldPlay )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !shouldPlay )
		{
			StopLeakLoop( 0.15f );
			return;
		}

		EnsureGasSoundsPreloaded();
		if ( !_leakLoopHandle.IsValid() || _leakLoopHandle.Finished )
		{
			var sf = ZGModContent.TryGetSoundFile( "mount://hl2/sound/ambient/water/leak_1.wav.vsnd" )
				?? ZGModContent.TryGetSoundFile( "mount://gmod/sound/ambient/water/leak_1.wav.vsnd" );
			var gameMixer = Sandbox.Audio.Mixer.FindMixerByName( "Game" );
			if ( sf is not null )
			{
				_leakLoopHandle = Sound.PlayFile( sf );
				if ( _leakLoopHandle.IsValid() )
				{
					if ( gameMixer is not null ) _leakLoopHandle.TargetMixer = gameMixer;
					_leakLoopHandle.ListenLocal = false;
					_leakLoopHandle.Position = WorldPosition;
					_leakLoopHandle.Distance = 900f;
					_leakLoopHandle.MinDistance = 48f;
					_leakLoopHandle.FalloffMode = SoundFalloffMode.Physical;
					_leakLoopHandle.Volume = 0.45f;
					_leakLoopHandle.Pitch = 1.0f;
				}
			}
			else
			{
				_leakLoopHandle = Sound.Play( ZSounds.SmokeHiss, WorldPosition );
				if ( _leakLoopHandle.IsValid() )
				{
					if ( gameMixer is not null ) _leakLoopHandle.TargetMixer = gameMixer;
					_leakLoopHandle.Volume = 0.35f;
					_leakLoopHandle.Pitch = 1.15f;
				}
			}
		}

		if ( _leakLoopHandle.IsValid() )
			_leakLoopHandle.Position = WorldPosition;
	}

	private void StopLeakLoop( float fade )
	{
		try
		{
			if ( _leakLoopHandle.IsValid() )
				_leakLoopHandle.Stop( fade );
		}
		catch { }
		_leakLoopHandle = null;
	}

	protected override void OnUpdate()
	{
		if ( !GameObject.IsValid() || !Scene.IsValid() ) return;
		if ( !_boundsReady ) EnsureBounds();

		if ( !Networking.IsHost && _appliedSyncedHoles != SyncedHoles )
			SyncHolesFromString();

		bool shouldPlayLoop = IsLeaking && Volume > 0.5f;
		if ( shouldPlayLoop || _leakLoopHandle.IsValid() )
			UpdateLeakLoopSound( shouldPlayLoop );

		if ( Time.Now < _nextTick ) return;

		if ( !_rbChecked )
		{
			_rbChecked = true;
			_rbCached = GetComponent<Rigidbody>( true );
		}
		var rb = _rbCached;
		bool hasRb = rb.IsValid();

		// Fast idle throttle for intact static barrels (no holes & no Rigidbody -> 1 Hz instead of 10 Hz!)
		if ( _holes.Count == 0 && !hasRb && !IsLeaking )
		{
			_nextTick = Time.Now + 1.0f;
			return;
		}
		_nextTick = Time.Now + 0.1f;

		var curVel = hasRb ? rb.Velocity : Vector3.Zero;

		// Exact sh_liquidystuff.lua:131-140 barrel liquid slosh on sudden impact/velocity change (>75 HU/s)
		if ( Networking.IsHost )
		{
			if ( !_hasLastVel )
			{
				_lastVel = curVel;
				_hasLastVel = true;
			}
			else if ( Volume > 1f && Time.Now >= _nextSlosh )
			{
				float diff = MathF.Abs( _lastVel.LengthSquared - curVel.LengthSquared );
				if ( diff > 75f * 75f )
				{
					_lastVel = curVel;
					_nextSlosh = Time.Now + 0.35f;
					float pitch = Game.Random.Float( 0.55f, 0.75f ) * Math.Clamp( 2f - Volume * 0.1f, 1f, 2f );
					PlaySloshRpc( WorldPosition, pitch );
				}
				else
				{
					_lastVel = curVel;
				}
			}
		}

		if ( _holes.Count == 0 || Volume <= 0.5f )
		{
			if ( Networking.IsHost && IsLeaking ) IsLeaking = false;
			return;
		}

		float fluidZ = ComputeFluidWorldZ( curVel );
		var worldCenter = GetWorldCenter();
		bool anyLeaking = false;

		foreach ( var (lp, ld) in _holes )
		{
			var wp = WorldTransform.PointToWorld( lp );
			if ( wp.z >= fluidZ + 1f ) continue;

			anyLeaking = true;
			if ( Networking.IsHost )
				Volume = Math.Max( 0f, Volume - 0.1f );

			if ( !Application.IsDedicatedServer )
			{
				var outward = wp - worldCenter;
				var dir = outward.LengthSquared > 0.25f ? outward.Normal : WorldTransform.NormalToWorld( ld );
				ZBloodSystem.SpawnGasDrop( Scene, wp, curVel + dir * 60f + Vector3.Random * 15f );
			}

			if ( Networking.IsHost && Time.Now >= _nextNode )
			{
				_nextNode = Time.Now + 0.2f;
				var tr = Scene.Trace.Ray( wp, wp + Vector3.Down * 256f )
					.IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "ragdoll", "effect", "trigger", "pickup" )
					.Run();
				if ( tr.Hit ) ZBloodSystem.AddGasNode( Scene, tr.HitPosition );
			}
		}

		if ( Networking.IsHost )
			IsLeaking = anyLeaking && Volume > 0.5f;
	}
}

public sealed class ZExplosionFlashLight : Component
{
	public Color BaseColor { get; set; } = new( 1.0f, 0.72f, 0.34f );
	public float Duration { get; set; } = 0.15f;
	private float _bornAt;
	private PointLight _light;

	protected override void OnEnabled()
	{
		_bornAt = Time.Now;
		_light = GetComponent<PointLight>();
		if ( _light.IsValid() )
		{
			_light.Shadows = false;
			_light.LightColor = BaseColor;
		}
	}

	protected override void OnUpdate()
	{
		if ( !_light.IsValid() ) return;
		float dur = MathF.Max( Duration, 0.04f );
		float t = (Time.Now - _bornAt) / dur;
		if ( t >= 1f )
		{
			_light.Enabled = false;
			Enabled = false;
			return;
		}
		float rem = 1f - t;
		_light.LightColor = BaseColor * (rem * rem);
	}
}

public sealed class ZAutoDestroy : Component
{
	[Property] public float Lifetime { get; set; } = 3f;
	private TimeSince _born = 0;

	protected override void OnStart() => _born = 0;

	protected override void OnUpdate()
	{
		if ( _born >= Lifetime && GameObject.IsValid() )
			GameObject.Destroy();
	}
}
