namespace ZCity;

/// <summary>
/// Hooks into s&amp;box's native Stage.UpdateBones at order -10 (strictly BEFORE SceneAnimationSystem at order 0).
/// Populates persistent SetBoneOverride poses for every player, bot, and active weapon so SceneAnimationSystem
/// atomically evaluates, bonemerges, and uploads GPU pose matrices with zero A-pose flicker and zero render races.
/// </summary>
public sealed class ZAnimStageSystem : GameObjectSystem<ZAnimStageSystem>
{
	private float _lastErrLogTime = -10f;
	private float _nextStandaloneScanAt = -10f;
	private readonly List<ZValveBipedRetarget> _standaloneRetargets = new();

	public ZAnimStageSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, -10, OnPreUpdateBones, "ZCity.PreUpdateBones" );
	}

	private void OnPreUpdateBones()
	{
		if ( !Scene.IsValid() || Scene.IsEditor ) return;
		var players = ZPlayer.GetAllInScene( Scene );
		for ( int i = 0; i < players.Count; i++ )
		{
			var ply = players[i];
			if ( !ply.IsValid() || !ply.Active ) continue;
			try
			{
				ply.PreBonesUpdate();
			}
			catch ( Exception ex )
			{
				if ( Time.Now - _lastErrLogTime >= 5f )
				{
					_lastErrLogTime = Time.Now;
					Log.Warning( $"[ZAnimStageSystem] PreBonesUpdate error on {ply.GameObject?.Name}: {ex.Message}" );
				}
			}
		}

		// Periodically discover any rare standalone ZValveBipedRetarget not driven by a ZPlayer (avoids per-frame Scene.GetAllComponents scan)
		if ( Time.Now >= _nextStandaloneScanAt )
		{
			_nextStandaloneScanAt = Time.Now + 1.5f;
			_standaloneRetargets.Clear();
			foreach ( var ret in Scene.GetAllComponents<ZValveBipedRetarget>() )
			{
				if ( ret.IsValid() && ret.Active && !ret.GetComponent<ZPlayer>().IsValid() )
					_standaloneRetargets.Add( ret );
			}
		}

		for ( int i = _standaloneRetargets.Count - 1; i >= 0; i-- )
		{
			var ret = _standaloneRetargets[i];
			if ( !ret.IsValid() || !ret.Active )
			{
				_standaloneRetargets.RemoveAt( i );
				continue;
			}
			try
			{
				ret.ApplyNow();
			}
			catch ( Exception ex )
			{
				if ( Time.Now - _lastErrLogTime >= 5f )
				{
					_lastErrLogTime = Time.Now;
					Log.Warning( $"[ZAnimStageSystem] Standalone retarget error on {ret.GameObject?.Name}: {ex.Message}" );
				}
			}
		}
	}
}
