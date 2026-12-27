namespace ZCity;

public sealed partial class ZFearStalker
{
	public ZPlayer Target { get; set; }

	private float _bornAt;
	private float _stareAccum;
	private float _nextLosCheckAt;
	private bool _cachedHasLos;
	private bool _crySent;
	private bool _screamed;

	private void Server_OnAwake()
	{
		_bornAt = Time.Now;
	}

	private void Server_OnStart()
	{
		_bornAt = Time.Now;
	}

	public static void ClearAll( Scene scene )
	{
		if ( !scene.IsValid() ) return;
		foreach ( var old in scene.GetAllComponents<ZFearStalker>().ToArray() )
		{
			if ( old.IsValid() ) old.GameObject.Destroy();
		}
	}

	public static ZFearStalker SpawnBehind( Scene scene, ZPlayer target )
	{
		if ( !Networking.IsHost || !scene.IsValid() || !target.IsValid() || !IsFearRoundActive() ) return null;
		ClearAll( scene );

		var eye = target.GetEyeTransform();
		var back = -eye.Forward.WithZ( 0 ).Normal;
		if ( back.LengthSquared < 0.01f ) back = Vector3.Backward;

		Vector3 spawnPos = Vector3.Zero;
		bool found = false;
		float[] yawOffsets = [ 0f, -35f, 35f ];
		float[] dists = [ 420f, 300f, 560f, 220f, 700f, 150f ];
		foreach ( var yaw in yawOffsets )
		{
			var dir = (Rotation.FromYaw( yaw ) * back).WithZ( 0 ).Normal;
			foreach ( var d in dists )
			{
				var cand = target.WorldPosition + dir * d + Vector3.Up * 36f;
				var tr = scene.Trace.Ray( eye.Position, cand )
					.IgnoreGameObjectHierarchy( target.GameObject )
					.WithoutTags( "player", "effect", "trigger", "pickup" ).Run();
				if ( tr.StartedSolid ) continue;
				var hit = tr.Hit ? tr.HitPosition - dir * 28f : cand;
				var gtr = scene.Trace.Ray( hit, hit + Vector3.Down * 180f )
					.IgnoreGameObjectHierarchy( target.GameObject )
					.WithoutTags( "player", "effect", "trigger", "pickup" ).Run();
				if ( gtr.Hit && !gtr.StartedSolid && gtr.Normal.z > 0.65f
					&& gtr.HitPosition.Distance( target.WorldPosition ) is >= 120f and <= 850f )
				{
					spawnPos = gtr.HitPosition + Vector3.Up * 2f;
					found = true;
					break;
				}
			}
			if ( found ) break;
		}
		if ( !found ) return null;

		var go = new GameObject( true, "ZFearStalker" );
		go.Tags.Add( "effect" );
		go.WorldPosition = spawnPos;
		var lookFlat = (target.WorldPosition - spawnPos).WithZ( 0 );
		go.WorldRotation = lookFlat.LengthSquared > 0.001f
			? Rotation.LookAt( lookFlat.Normal, Vector3.Up )
			: Rotation.Identity;

		var smr = go.AddComponent<SkinnedModelRenderer>();
		smr.UseAnimGraph = false;
		smr.RenderType = ModelRenderer.ShadowRenderType.Off;
		var resolved = ZGModContent.ResolvePath( "mount://gmod/models/zcity/m/male_06.mdl.vmdl" );
		var blackMat = Material.Load( "materials/dev/primary_black.vmat" );
		var mdl = ZGModContent.GetModelOrFallback( resolved, ZModels.Human, m =>
		{
			if ( smr.IsValid() && m is not null )
			{
				smr.Model = m;
				if ( blackMat is not null ) smr.MaterialOverride = blackMat;
				smr.Tint = Color.Black;
				ApplyStalkerSequence( smr, rushing: false );
			}
		}, out bool _ );
		if ( mdl is not null )
		{
			smr.Model = mdl;
			ApplyStalkerSequence( smr, rushing: false );
		}
		if ( blackMat is not null ) smr.MaterialOverride = blackMat;
		smr.Tint = Color.Black;

		var comp = go.AddComponent<ZFearStalker>();
		comp.Target = target;
		comp.TargetId = target.GameObject.Id;
		comp._bornAt = Time.Now;
		go.NetworkSpawn( true, null );
		return comp;
	}

	private void Server_OnUpdate()
	{
		if ( !Networking.IsHost || !Scene.IsValid() ) return;
		if ( !IsFearRoundActive() || !Target.IsValid() || !Target.Organism.IsValid() || !Target.Organism.Alive || Time.Now - _bornAt > 60f )
		{
			GameObject.Destroy();
			return;
		}

		if ( !_crySent && Time.Now - _bornAt >= 1.0f )
		{
			_crySent = true;
			PlayCryRpc( WorldPosition + Vector3.Up * 56f );
		}

		var toTarget = Target.WorldPosition - WorldPosition;
		float dist = toTarget.Length;
		if ( toTarget.WithZ( 0 ).LengthSquared > 0.01f )
			WorldRotation = Rotation.LookAt( toTarget.WithZ( 0 ).Normal, Vector3.Up );

		if ( !IsRushing )
		{
			var eye = Target.GetEyeTransform();
			var chestPos = WorldPosition + Vector3.Up * 36f;
			var headPos = WorldPosition + Vector3.Up * 56f;
			float dot = MathF.Max(
				Vector3.Dot( eye.Forward.Normal, (chestPos - eye.Position).Normal ),
				Vector3.Dot( eye.Forward.Normal, (headPos - eye.Position).Normal ) );
			if ( dot > 0.75f && dist < 850f )
			{
				if ( Time.Now >= _nextLosCheckAt )
				{
					_nextLosCheckAt = Time.Now + 0.1f;
					_cachedHasLos = !Scene.Trace.Ray( eye.Position, chestPos )
							.IgnoreGameObjectHierarchy( Target.GameObject )
							.IgnoreGameObjectHierarchy( GameObject )
							.WithoutTags( "effect", "trigger", "pickup" ).Run().Hit
						|| !Scene.Trace.Ray( eye.Position, headPos )
							.IgnoreGameObjectHierarchy( Target.GameObject )
							.IgnoreGameObjectHierarchy( GameObject )
							.WithoutTags( "effect", "trigger", "pickup" ).Run().Hit;
				}

				if ( _cachedHasLos )
				{
					_stareAccum += Time.Delta;
					if ( _stareAccum >= 1.0f )
					{
						IsRushing = true;
						if ( !_screamed )
						{
							_screamed = true;
							PlayScreamRpc( headPos );
						}
					}
				}
			}
			else
			{
				_stareAccum = Math.Max( 0f, _stareAccum - Time.Delta * 0.5f );
			}
		}
		else
		{
			float t = Math.Clamp( 15f * Time.Delta, 0f, 0.85f );
			WorldPosition = Vector3.Lerp( WorldPosition, Target.WorldPosition, t );
			if ( WorldPosition.Distance( Target.WorldPosition ) < 50f )
			{
				Target.Organism.LastDeathCause = "Taken by the darkness";
				Target.Organism.KillOrganism();
				foreach ( var ply in Scene.GetAllComponents<ZPlayer>() )
				{
					if ( ply.IsValid() && !ply.IsBot )
						ply.TriggerFearBlackoutRpc( 1.1f );
				}
				GameObject.Destroy();
			}
		}
	}
}
