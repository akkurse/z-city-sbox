namespace ZCity;

/// <summary>
/// Normalizes bone names between Source 1 mount:// models ("ValveBiped.Bip01_Pelvis", "L Hand")
/// and native s&amp;box ModelDoc compiled models ("ValveBiped_Bip01_Pelvis", "L_Hand"), where
/// ModelDoc's CleanBoneName replaces any character outside [a-zA-Z0-9_] with '_'.
/// </summary>
public static class ZBoneUtil
{
	public static string Sanitize( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return name ?? "";
		bool dirty = false;
		for ( int i = 0; i < name.Length; i++ )
		{
			char c = name[i];
			if ( !((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_') )
			{
				dirty = true;
				break;
			}
		}
		if ( !dirty ) return name;

		var buf = new char[name.Length];
		for ( int i = 0; i < name.Length; i++ )
		{
			char c = name[i];
			buf[i] = ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_') ? c : '_';
		}
		return new string( buf );
	}

	public static bool NameEquals( string a, string b )
	{
		if ( string.Equals( a, b, StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( string.IsNullOrEmpty( a ) || string.IsNullOrEmpty( b ) || a.Length != b.Length ) return false;
		for ( int i = 0; i < a.Length; i++ )
		{
			char ca = a[i];
			char cb = b[i];
			if ( ca == cb ) continue;
			char sa = ((ca >= 'a' && ca <= 'z') || (ca >= 'A' && ca <= 'Z') || (ca >= '0' && ca <= '9') || ca == '_') ? char.ToLowerInvariant( ca ) : '_';
			char sb = ((cb >= 'a' && cb <= 'z') || (cb >= 'A' && cb <= 'Z') || (cb >= '0' && cb <= '9') || cb == '_') ? char.ToLowerInvariant( cb ) : '_';
			if ( sa != sb ) return false;
		}
		return true;
	}

	public static bool HasValveBipedPrefix( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return false;
		return name.StartsWith( "ValveBiped.", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "ValveBiped_", StringComparison.OrdinalIgnoreCase );
	}

	public static BoneCollection.Bone GetBone( Model model, string name )
	{
		if ( model is null || model.Bones is null || string.IsNullOrEmpty( name ) ) return null;
		var b = model.Bones.GetBone( name );
		if ( b is not null ) return b;
		string san = Sanitize( name );
		return !ReferenceEquals( san, name ) ? model.Bones.GetBone( san ) : null;
	}

	public static GameObject GetBoneObject( SkinnedModelRenderer smr, string name )
	{
		if ( !smr.IsValid() || string.IsNullOrEmpty( name ) ) return null;
		var go = smr.GetBoneObject( name );
		if ( go.IsValid() ) return go;
		string san = Sanitize( name );
		return !ReferenceEquals( san, name ) ? smr.GetBoneObject( san ) : null;
	}

	public static bool TryGetBoneTransform( SkinnedModelRenderer smr, string name, out Transform tx )
	{
		tx = default;
		if ( !smr.IsValid() || string.IsNullOrEmpty( name ) ) return false;
		if ( smr.TryGetBoneTransform( name, out tx ) ) return true;
		string san = Sanitize( name );
		return !ReferenceEquals( san, name ) && smr.TryGetBoneTransform( san, out tx );
	}

	public static PhysicsBody GetBody( PhysicsGroup group, string name )
	{
		if ( group is null || string.IsNullOrEmpty( name ) ) return null;
		var body = group.GetBody( name );
		if ( body is not null && body.IsValid() ) return body;
		string san = Sanitize( name );
		if ( !ReferenceEquals( san, name ) )
		{
			body = group.GetBody( san );
			if ( body is not null && body.IsValid() ) return body;
		}
		return null;
	}
}
