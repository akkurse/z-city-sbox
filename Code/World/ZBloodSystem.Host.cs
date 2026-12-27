namespace ZCity;

public sealed partial class ZBloodSystem
{
	public static void IgniteGasNear( Scene scene, Vector3 pos, float radius = 64f, GameObject attacker = null )
	{
		if ( !Networking.IsHost || !scene.IsValid() || !IsFiniteVec( pos ) ) return;
		var sys = scene.GetSystem<ZBloodSystem>();
		if ( sys is null ) return;
		var safeAttacker = attacker.IsValid() ? attacker : null;
		float r2 = radius * radius;
		for ( int i = 0; i < sys._gasNodes.Count; i++ )
		{
			var n = sys._gasNodes[i];
			if ( !n.Burning && n.Pos.DistanceSquared( pos ) <= r2 )
			{
				n.Burning = true;
				n.BurnUntil = Time.Now + 30f;
				n.Attacker = safeAttacker;
				sys._gasNodes[i] = n;
				ZFireZone.Spawn( scene, n.Pos, 18f, safeAttacker );
				CookOffPuncturedBarrelsNear( scene, n.Pos, 56f, safeAttacker );
			}
		}
		CookOffPuncturedBarrelsNear( scene, pos, MathF.Max( radius, 56f ), safeAttacker );
	}

	private void TickGasNodes()
	{
		float now = Time.Now;
		for ( int i = _gasNodes.Count - 1; i >= 0; i-- )
		{
			var n = _gasNodes[i];
			if ( now >= n.BurnUntil ) { _gasNodes.RemoveAt( i ); continue; }
			if ( !n.Burning ) continue;
			var attr = n.Attacker.IsValid() ? n.Attacker : null;
			CookOffPuncturedBarrelsNear( Scene, n.Pos, 56f, attr );
			for ( int j = 0; j < _gasNodes.Count; j++ )
			{
				if ( i == j || _gasNodes[j].Burning ) continue;
				if ( _gasNodes[j].Pos.DistanceSquared( n.Pos ) < 2048f )
				{
					var other = _gasNodes[j];
					other.Burning = true;
					other.BurnUntil = now + 30f;
					other.Attacker = attr;
					_gasNodes[j] = other;
					ZFireZone.Spawn( Scene, other.Pos, 18f, attr );
					CookOffPuncturedBarrelsNear( Scene, other.Pos, 56f, attr );
				}
			}
		}
	}

	private static void CookOffPuncturedBarrelsNear( Scene scene, Vector3 ignitePos, float radius, GameObject attacker )
	{
		if ( !Networking.IsHost || !scene.IsValid() || ZGasLeak.All.Count == 0 ) return;
		float r2 = radius * radius;
		var safeAttacker = attacker.IsValid() ? attacker : null;
		// Snapshot only if needed? Iterate over small static list via temporary copy only when ActiveLeaks has items
		ZGasLeak[] snapshot = null;
		int count = 0;
		foreach ( var l in ZGasLeak.All )
		{
			if ( !l.IsValid() || l.Scene != scene || !l.Active || !l.HasActiveHoles || l.Volume <= 0.5f ) continue;
			if ( l.GetWorldCenter().DistanceSquared( ignitePos ) > r2 && l.WorldPosition.DistanceSquared( ignitePos ) > r2 ) continue;
			snapshot ??= new ZGasLeak[ZGasLeak.All.Count];
			snapshot[count++] = l;
		}
		for ( int i = 0; i < count; i++ )
		{
			var leak = snapshot[i];
			if ( !leak.IsValid() || !leak.TryConsumeCookOffTick() ) continue;

			ZFireZone.Spawn( scene, leak.WorldPosition + Vector3.Up * 6f, 16f, safeAttacker );
			var expProp = leak.GetComponent<ZExplosiveProp>();
			if ( expProp.IsValid() )
				expProp.TakeHit( 62.5f, safeAttacker, isBurn: true );
		}
	}
}
