namespace ZCity;

public sealed partial class ZPlayerData
{
	public void UpdateRoundKarmaGain()
	{
		if ( !Networking.IsHost ) return;
		KarmaGain = Guilt < 1f ? Math.Clamp( KarmaGain + 0.25f, 0.75f, 1.5f ) : 0.75f;
		Guilt = 0f;
		if ( !IsBot && (!Networking.IsActive || Network.Owner is not null) )
			SaveLocalKarmaRpc( Karma );
	}

	public void SetPlayerColor( float r, float g, float b )
	{
		if ( !Networking.IsHost ) return;
		ColorR = float.IsFinite( r ) ? Math.Clamp( r, 0f, 1f ) : 0.72f;
		ColorG = float.IsFinite( g ) ? Math.Clamp( g, 0f, 1f ) : 0.12f;
		ColorB = float.IsFinite( b ) ? Math.Clamp( b, 0f, 1f ) : 0.12f;
	}

	public void ClampVitals()
	{
		if ( !Networking.IsHost ) return;
		Karma = float.IsFinite( Karma ) ? Math.Clamp( Karma, 0f, 120f ) : 100f;
		Guilt = float.IsFinite( Guilt ) ? Math.Max( Guilt, 0f ) : 0f;
		Money = Math.Max( Money, 0 );
		RadioChannelTenths = Math.Clamp( RadioChannelTenths, 875, 1080 );
	}

	public void AddKarma( float delta )
	{
		if ( !Networking.IsHost || !float.IsFinite( delta ) ) return;
		Karma = Math.Clamp( Karma + delta, 0f, 120f );
	}

	public void AddMoney( int delta )
	{
		if ( !Networking.IsHost ) return;
		Money = Math.Max( 0, Money + delta );
	}

	public void SetRadioChannel( int tenths )
	{
		if ( !Networking.IsHost ) return;
		RadioChannelTenths = Math.Clamp( tenths, 875, 1080 );
	}

	private void Server_ApplySavedKarma( float karma )
	{
		if ( !Networking.IsHost || IsBot || _savedKarmaApplied ) return;
		if ( Rpc.Caller is not null && Network.Owner is not null && Rpc.Caller != Network.Owner ) return;
		_savedKarmaApplied = true;
		if ( float.IsFinite( karma ) )
			Karma = Math.Clamp( karma, 0f, 120f );
	}

	private void Server_ApplySavedExperience( int exp, float skill, int kills, int deaths, int suicides )
	{
		if ( !Networking.IsHost || IsBot || _savedExperienceApplied ) return;
		if ( Rpc.Caller is not null && Network.Owner is not null && Rpc.Caller != Network.Owner ) return;
		if ( Experience > 0 || Kills > 0 || Deaths > 0 || Suicides > 0 )
		{
			_savedExperienceApplied = true;
			return;
		}
		_savedExperienceApplied = true;
		Experience = Math.Clamp( exp, 0, 500000 );
		Skill = float.IsFinite( skill ) ? Math.Clamp( skill, 0f, 100f ) : 0f;
		Kills = Math.Clamp( kills, 0, 100000 );
		Deaths = Math.Clamp( deaths, 0, 100000 );
		Suicides = Math.Clamp( suicides, 0, 100000 );
	}
}
