using Sandbox.Audio;

namespace ZCity;

public static class ZMath
{
	// =========================================================================
	// Exact Z-City timing, lerp & easing primitives (lua/homigrad/sh_utility.lua)
	// =========================================================================
	public static float FtLerped { get; private set; } = 1f / 66f;
	private static int _lastFtFrame = -1;
	private static readonly HashSet<string> MissingSoundEvents = new( StringComparer.OrdinalIgnoreCase );

	public static void UpdateFrameTime( float dt )
	{
		if ( float.IsNaN( dt ) || float.IsInfinity( dt ) ) return;
		int frame = Time.Now.GetHashCode(); // called once per render/think tick; guard against multi-player calls
		if ( _lastFtFrame == frame ) return;
		_lastFtFrame = frame;
		if ( float.IsNaN( FtLerped ) || float.IsInfinity( FtLerped ) ) FtLerped = 1f / 66f;
		FtLerped = MathX.Lerp( FtLerped, Math.Clamp( dt, 0.001f, 0.1f ), 0.5f );
	}

	/// <summary>GLua-safe math.Clamp that never throws ArgumentException when min &gt; max (returns min(max(v, min), max)).</summary>
	public static float Clamp( float v, float min, float max )
		=> MathF.Min( MathF.Max( v, min ), max );

	/// <summary>Exact Source 1 Hor+ conversion: GMod 4:3 horizontal FOV -> vertical FOV (for CameraComponent.Axis.Vertical).</summary>
	public static float GModFovToVertical( float gmod43FovDeg )
	{
		float halfRad = Clamp( gmod43FovDeg, 0.5f, 165f ) * (MathF.PI / 360f);
		return 2f * MathF.Atan( MathF.Tan( halfRad ) * 0.75f ) * (180f / MathF.PI);
	}

	/// <summary>Shortest-path quaternion SLERP between two Angles (matches GLua LerpAngle, unlike linear Angles.Lerp).</summary>
	public static Angles SlerpAngles( Angles a, Angles b, float t )
		=> Rotation.Slerp( a.ToRotation(), b.ToRotation(), Clamp( t, 0f, 1f ) ).Angles();

	public static float FrameTimeClamped( float? ft = null )
	{
		float f = ft ?? FtLerped;
		return Math.Clamp( 1f - MathF.Exp( -0.5f * f ), 0f, 0.02f );
	}

	/// <summary>NOTE: smaller lerp = FASTER convergence (e.g. 0.0001 ≈ instant, 0.2 = slower).</summary>
	public static float LerpFrameTime( float lerp, float? ft = null )
	{
		float f = ft ?? FtLerped;
		if ( lerp <= 0f ) return 1f;
		if ( lerp >= 1f ) return 0f;
		return Math.Clamp( 1f - MathF.Pow( lerp, f ), 0f, 1f );
	}

	/// <summary>NOTE: larger lerp = FASTER convergence (exact sh_utility.lua:213-214: only exact 1 returns 1 immediately).</summary>
	public static float LerpFrameTime2( float lerp, float? ft = null )
	{
		if ( lerp == 1f ) return 1f;
		if ( lerp <= 0f ) return 0f;
		return Math.Clamp( lerp * FrameTimeClamped( ft ) * 150f, 0f, 1f );
	}

	public static float LerpFT( float lerp, float source, float set, float? ft = null )
		=> source + (set - source) * LerpFrameTime2( lerp, ft );

	public static Vector3 LerpVectorFT( float lerp, Vector3 source, Vector3 set, float? ft = null )
		=> Vector3.Lerp( source, set, LerpFrameTime2( lerp, ft ) );

	public static Angles LerpAngleFT( float lerp, Angles source, Angles set, float? ft = null )
		=> SlerpAngles( source, set, LerpFrameTime2( lerp, ft ) );

	public static Rotation LerpRotationFT( float lerp, Rotation source, Rotation set, float? ft = null )
		=> Rotation.Slerp( source, set, LerpFrameTime2( lerp, ft ) );

	public static float Qerp( float delta, float a, float b )
		=> MathX.Lerp( a, b, Math.Clamp( -delta * delta + 2f * delta, 0f, 1f ) );

	// GLua math.ease parity
	public static float InSine( float x ) => 1f - MathF.Cos( Math.Clamp( x, 0f, 1f ) * MathF.PI * 0.5f );
	public static float OutSine( float x ) => MathF.Sin( Math.Clamp( x, 0f, 1f ) * MathF.PI * 0.5f );
	public static float InOutSine( float x ) => -(MathF.Cos( MathF.PI * Math.Clamp( x, 0f, 1f ) ) - 1f) * 0.5f;
	public static float InOutCubic( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		return x < 0.5f ? 4f * x * x * x : 1f - MathF.Pow( -2f * x + 2f, 3f ) * 0.5f;
	}
	public static float InExpo( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		return x <= 0f ? 0f : MathF.Pow( 2f, 10f * x - 10f );
	}
	public static float OutBack( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		const float c1 = 1.70158f;
		const float c3 = c1 + 1f;
		return 1f + c3 * MathF.Pow( x - 1f, 3f ) + c1 * MathF.Pow( x - 1f, 2f );
	}
	public static float InBack( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		const float c1 = 1.70158f;
		const float c3 = c1 + 1f;
		return c3 * x * x * x - c1 * x * x;
	}
	public static float InOutBack( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		const float c1 = 1.70158f;
		const float c2 = c1 * 1.525f;
		return x < 0.5f
			? (MathF.Pow( 2f * x, 2f ) * ((c2 + 1f) * 2f * x - c2)) * 0.5f
			: (MathF.Pow( 2f * x - 2f, 2f ) * ((c2 + 1f) * (x * 2f - 2f) + c2) + 2f) * 0.5f;
	}

	public static float NormalizeAngle( float a )
	{
		a = (a + 180f) % 360f;
		if ( a < 0f ) a += 360f;
		return a - 180f;
	}

	public static Angles NormalizeAngles( Angles a )
		=> new( NormalizeAngle( a.pitch ), NormalizeAngle( a.yaw ), NormalizeAngle( a.roll ) );

	/// <summary>Matches GLua math.AngleDifference(dest, src) in [-180, 180].</summary>
	public static float AngleDifference( float dest, float src ) => NormalizeAngle( dest - src );

	public static float ApproachAngle( float cur, float target, float inc )
		=> NormalizeAngle( cur + Math.Clamp( AngleDifference( target, cur ), -MathF.Abs( inc ), MathF.Abs( inc ) ) );

	/// <summary>Matches sh_inertia.lua per-axis approach_vector (not Euclidean!).</summary>
	public static Vector3 ApproachVector( Vector3 from, Vector3 to, float change )
		=> new( Approach( from.x, to.x, change ), Approach( from.y, to.y, change ), Approach( from.z, to.z, change ) );

	public static Vector3 ClampComponents( Vector3 v, float maxAbs )
		=> new( Math.Clamp( v.x, -maxAbs, maxAbs ), Math.Clamp( v.y, -maxAbs, maxAbs ), Math.Clamp( v.z, -maxAbs, maxAbs ) );

	public static Angles ClampComponents( Angles a, float maxAbs )
		=> new( Math.Clamp( a.pitch, -maxAbs, maxAbs ), Math.Clamp( a.yaw, -maxAbs, maxAbs ), Math.Clamp( a.roll, -maxAbs, maxAbs ) );

	/// <summary>Exact GLua LocalToWorld(lpos, lang, wpos, wang) matching Source right-handed coordinates.</summary>
	public static (Vector3 Pos, Angles Ang) LocalToWorld( Vector3 lpos, Angles lang, Vector3 wpos, Angles wang )
	{
		var wr = wang.ToRotation();
		var pos = wpos + wr * lpos;
		var rot = wr * lang.ToRotation();
		return (pos, rot.Angles());
	}

	/// <summary>Exact GLua LocalToWorld using Rotation.</summary>
	public static Transform LocalToWorld( Vector3 lpos, Rotation lrot, Vector3 wpos, Rotation wrot )
		=> new( wpos + wrot * lpos, wrot * lrot );

	/// <summary>Exact GLua WorldToLocal(pos, ang, originPos, originAng).</summary>
	public static (Vector3 Pos, Angles Ang) WorldToLocal( Vector3 pos, Angles ang, Vector3 originPos, Angles originAng )
	{
		var inv = originAng.ToRotation().Inverse;
		var lpos = inv * (pos - originPos);
		var lrot = inv * ang.ToRotation();
		return (lpos, lrot.Angles());
	}

	/// <summary>Exact GLua WorldToLocal for direction/position with Angles.</summary>
	public static Vector3 WorldToLocalPos( Vector3 pos, Vector3 originPos, Angles originAng )
		=> originAng.ToRotation().Inverse * (pos - originPos);

	/// <summary>Exact GLua util.DistanceToLine(lineStart, lineEnd, point) returning (dist, nearest, distAlongLine).</summary>
	public static (float Dist, Vector3 Nearest, float Along) DistanceToLine( Vector3 lineStart, Vector3 lineEnd, Vector3 point )
	{
		var dir = lineEnd - lineStart;
		float len = dir.Length;
		if ( len < 0.00001f ) return (point.Distance( lineStart ), lineStart, 0f);
		var n = dir / len;
		float along = Vector3.Dot( point - lineStart, n );
		var nearest = lineStart + n * along;
		return (point.Distance( nearest ), nearest, along);
	}

	/// <summary>
	/// Matches Source ManipulateBoneAngles(Angle(p, y, r)) local rotation applied on a bone.
	/// </summary>
	public static Rotation BoneManipRotation( Angles a ) => a.ToRotation();

	public static Angles AngleRand( float min = -1f, float max = 1f )
	{
		if ( min > max ) (min, max) = (max, min);
		return new( Game.Random.Float( min, max ), Game.Random.Float( min, max ), Game.Random.Float( min, max ) );
	}

	public static Vector3 VectorRand( float min = -1f, float max = 1f )
	{
		if ( min > max ) (min, max) = (max, min);
		return new( Game.Random.Float( min, max ), Game.Random.Float( min, max ), Game.Random.Float( min, max ) );
	}

	public static float HalfValue2( float value, float max, float k )
	{
		float denom = max * k;
		if ( denom <= 0.0001f ) return 1f;
		return Math.Clamp( value / denom, 0f, 1f );
	}

	public static float HalfValue( float value, float max, float k )
	{
		float denom = max * k;
		if ( denom <= 0.0001f ) return 0f;
		return Math.Max( value - denom, 0f ) / denom;
	}

	public static float Approach( float current, float target, float delta )
	{
		delta = MathF.Abs( delta );
		if ( current < target ) return Math.Min( current + delta, target );
		if ( current > target ) return Math.Max( current - delta, target );
		return target;
	}

	public static float Remap( float value, float inMin, float inMax, float outMin, float outMax, bool clamp = true )
	{
		if ( MathF.Abs( inMax - inMin ) < 0.00001f ) return outMin;
		float t = (value - inMin) / (inMax - inMin);
		if ( clamp ) t = Math.Clamp( t, 0f, 1f );
		return outMin + (outMax - outMin) * t;
	}

	public static float CalculateWeight( float weight, float maxWeight = 250f )
	{
		return 1f / (Math.Max( 0f, weight ) / maxWeight + 1f);
	}

	public static bool IsBloodCompatible( ZBloodType donor, ZBloodType recipient )
	{
		return donor switch
		{
			ZBloodType.ONeg => recipient != ZBloodType.CNeg,
			ZBloodType.OPos => recipient is ZBloodType.OPos or ZBloodType.APos or ZBloodType.BPos or ZBloodType.ABPos,
			ZBloodType.ANeg => recipient is ZBloodType.ANeg or ZBloodType.APos or ZBloodType.ABNeg or ZBloodType.ABPos,
			ZBloodType.APos => recipient is ZBloodType.APos or ZBloodType.ABPos,
			ZBloodType.BNeg => recipient is ZBloodType.BNeg or ZBloodType.BPos or ZBloodType.ABNeg or ZBloodType.ABPos,
			ZBloodType.BPos => recipient is ZBloodType.BPos or ZBloodType.ABPos,
			ZBloodType.ABNeg => recipient is ZBloodType.ABNeg or ZBloodType.ABPos,
			ZBloodType.ABPos => recipient == ZBloodType.ABPos,
			ZBloodType.CNeg => true,
			_ => false
		};
	}

	public static string BloodTypeName( ZBloodType bt ) => bt switch
	{
		ZBloodType.ONeg => "O-",
		ZBloodType.OPos => "O+",
		ZBloodType.ANeg => "A-",
		ZBloodType.APos => "A+",
		ZBloodType.BNeg => "B-",
		ZBloodType.BPos => "B+",
		ZBloodType.ABNeg => "AB-",
		ZBloodType.ABPos => "AB+",
		ZBloodType.CNeg => "C-",
		_ => "O-"
	};

	public static ZBloodType RandomHumanBloodType()
	{
		return (ZBloodType)Game.Random.Int( 0, 7 );
	}

	public static Color RoleColor( ZRole role ) => role switch
	{
		ZRole.Traitor or ZRole.Terrorist or ZRole.Bloodz or ZRole.Stalker => new Color( 0.86f, 0.18f, 0.18f ),
		ZRole.Gunman or ZRole.Sheriff => new Color( 0.68f, 0.42f, 0.92f ),
		ZRole.Police or ZRole.SWAT or ZRole.Combine or ZRole.Metrocop => new Color( 0.22f, 0.52f, 0.95f ),
		ZRole.NationalGuard or ZRole.Groove or ZRole.Defender or ZRole.Commander => new Color( 0.25f, 0.72f, 0.34f ),
		ZRole.Rebel or ZRole.Rioter or ZRole.Freeman => new Color( 0.92f, 0.54f, 0.18f ),
		ZRole.Grenadier => new Color( 0.78f, 0.36f, 0.08f ),
		ZRole.Slugcat => new Color( 0.78f, 0.10f, 0.10f ),
		ZRole.Infected or ZRole.Zombie => new Color( 0.56f, 0.82f, 0.22f ),
		ZRole.Fighter or ZRole.Sandbox => new Color( 0.88f, 0.78f, 0.28f ),
		ZRole.Innocent => new Color( 0.32f, 0.72f, 0.48f ),
		_ => new Color( 0.72f, 0.75f, 0.80f )
	};

	public static Color TeamColor( ZTeam team ) => team switch
	{
		ZTeam.Traitor or ZTeam.Terrorist or ZTeam.Bloodz => new Color( 0.86f, 0.20f, 0.20f ),
		ZTeam.Police or ZTeam.Combine => new Color( 0.22f, 0.54f, 0.96f ),
		ZTeam.Rebel or ZTeam.Rioter => new Color( 0.92f, 0.56f, 0.18f ),
		ZTeam.Groove or ZTeam.Innocent => new Color( 0.28f, 0.74f, 0.38f ),
		ZTeam.Infected or ZTeam.Zombie => new Color( 0.58f, 0.84f, 0.22f ),
		_ => new Color( 0.75f, 0.77f, 0.82f )
	};

	public static string RoleTitle( ZRole role ) => role switch
	{
		ZRole.Innocent => "INNOCENT",
		ZRole.Gunman => "GUNMAN",
		ZRole.Sheriff => "SHERIFF",
		ZRole.Traitor => "TRAITOR",
		ZRole.Police => "POLICE OFFICER",
		ZRole.SWAT => "SWAT OPERATOR",
		ZRole.NationalGuard => "NATIONAL GUARD",
		ZRole.Terrorist => "TERRORIST",
		ZRole.Rebel => "RESISTANCE",
		ZRole.Combine => "COMBINE SOLDIER",
		ZRole.Metrocop => "CIVIL PROTECTION",
		ZRole.Rioter => "RIOTER",
		ZRole.Bloodz => "BLOODZ",
		ZRole.Groove => "GROVE STREET",
		ZRole.Fighter => "FIGHTER",
		ZRole.Defender => "DEFENDER",
		ZRole.Commander => "COMMANDER",
		ZRole.Infected => "INFECTED",
		ZRole.Zombie => "ZOMBIE",
		ZRole.Stalker => "THE STALKER",
		ZRole.Slugcat => "SLUGCAT",
		ZRole.Freeman => "FREEMAN",
		ZRole.Grenadier => "GRENADIER",
		ZRole.Sandbox => "SANDBOX",
		_ => "SPECTATOR"
	};

	public static string RoleDescription( ZRole role, ZTraitorSubRole sub = ZTraitorSubRole.Standard, ZProfession prof = ZProfession.Civilian ) => role switch
	{
		ZRole.Traitor => $"Eliminate all innocents. Avoid detection. Press [M] to open the Traitor Shop. Specialty: {sub}.",
		ZRole.Gunman => "You carry a concealed firearm. Protect the innocent and stop the traitor.",
		ZRole.Sheriff => "Keep order in the town. Stop the outlaw with your revolver.",
		ZRole.Innocent => $"You are a {prof}. Survive, find loot, help the wounded, and wait for police or stop the killer.",
		ZRole.Police => "Respond to the emergency! Neutralize armed hostiles and arrest suspects.",
		ZRole.SWAT => "High-threat tactical response. Breach, flash, and clear all hostiles.",
		ZRole.NationalGuard => "Military containment. Eliminate hostile insurgents and secure the block.",
		ZRole.Terrorist => "Eliminate opposing forces or plant the explosive at Site A/B.",
		ZRole.Rebel => "Fight for freedom against occupying forces. Watch your bleeding.",
		ZRole.Combine => "Pacify the sector. Eliminate anti-citizen insurgents.",
		ZRole.Metrocop => "Enforce order. Restrain or neutralize rioters.",
		ZRole.Rioter => "Break the police line and overwhelm the riot squad.",
		ZRole.Bloodz => "Eliminate rival Grove Street members and claim the turf.",
		ZRole.Groove => "Eliminate rival Bloodz members and claim the turf.",
		ZRole.Fighter => "Every fighter for themselves. Last one standing or highest kills wins.",
		ZRole.Defender => "Hold the block against incoming waves of infected and hostiles.",
		ZRole.Commander => "Lead the squad. Press [M] to call in supply drops, medkits, and support.",
		ZRole.Infected => "Infect and assimilate all survivors before the outbreak is contained.",
		ZRole.Zombie => "Hunt and overwhelm the defenders.",
		ZRole.Stalker => "Hunt the survivors in the dark. Strike silently from the shadows.",
		ZRole.Slugcat => "Survive and eliminate the other Slugcats. Use your variant's unique ability!",
		ZRole.Freeman => "Lead the Resistance against the Combine occupation. HEV suit equipped.",
		ZRole.Grenadier => "Provide explosive and heavy firepower to support the Resistance squad.",
		ZRole.Sandbox => "Free practice mode. Press [M] to spawn any weapon, armor, medicine, or AI bots.",
		_ => "Observing the ongoing round."
	};

	public static string GameModeTitle( ZGameModeId id ) => id switch
	{
		ZGameModeId.Homicide => "Homicide",
		ZGameModeId.TDM => "Team Deathmatch",
		ZGameModeId.CStrike => "Counter-Strike (Bomb)",
		ZGameModeId.DM => "Deathmatch (FFA)",
		ZGameModeId.Riot => "Riot Control",
		ZGameModeId.GangWars => "Gang Wars",
		ZGameModeId.CrisisResponse => "Crisis Response",
		ZGameModeId.Defense => "Wave Defense",
		ZGameModeId.HL2DM => "HL2: Resistance vs Combine",
		ZGameModeId.HomicideFear => "Homicide: Fear",
		ZGameModeId.Pathowogen => "Pathowogen Outbreak",
		ZGameModeId.Superfighters => "Superfighters Arena",
		ZGameModeId.ScugArena => "Slug Arena",
		ZGameModeId.Coop => "CO-OP",
		ZGameModeId.Sandbox => "Sandbox / Practice",
		_ => id.ToString()
	};

	public static string SubModeTitle( ZHomicideSubMode s ) => s switch
	{
		ZHomicideSubMode.Standard => "Standard",
		ZHomicideSubMode.StateOfEmergency => "State of Emergency",
		ZHomicideSubMode.WildWest => "Wild West",
		ZHomicideSubMode.GunFreeZone => "Gun-Free Zone",
		ZHomicideSubMode.Hardcore => "Hardcore",
		ZHomicideSubMode.TraitorDuo => "Traitor Duo",
		ZHomicideSubMode.Fear => "Fear",
		ZHomicideSubMode.SuicideLunatic => "Suicide Lunatic",
		ZHomicideSubMode.SuperMario => "Super Mario",
		_ => s.ToString()
	};

	public static string DefenseSubModeTitle( ZDefenseSubMode s ) => s switch
	{
		ZDefenseSubMode.Standard => "Standard",
		ZDefenseSubMode.Extended => "Extended",
		ZDefenseSubMode.Zombie => "Zombie",
		_ => s.ToString()
	};

	public static string GameModeFullTitle( ZGameModeId id, ZHomicideSubMode hsub, ZDefenseSubMode dsub ) => id switch
	{
		ZGameModeId.Homicide => $"Homicide ({SubModeTitle( hsub )})",
		ZGameModeId.Defense => $"Wave Defense ({DefenseSubModeTitle( dsub )})",
		_ => GameModeTitle( id )
	};

	/// <summary>Exact original GMod Z-City Lua round-start intro header titles.</summary>
	public static string GameModeIntroTitle( ZGameModeId id, ZHomicideSubMode hsub, ZDefenseSubMode dsub, int cstrikeRound = 0 ) => id switch
	{
		ZGameModeId.Homicide => $"Homicide | {SubModeTitle( hsub )}",
		ZGameModeId.HomicideFear => "Homicide | Fear",
		ZGameModeId.TDM => "ZBattle | Team Deathmatch",
		ZGameModeId.CStrike => cstrikeRound > 0 ? $"ZBattle | Counter-Strike · Round {cstrikeRound}/5" : "ZBattle | Counter-Strike",
		ZGameModeId.DM => "Homicide | DeathMatch",
		ZGameModeId.Riot => "Homicide | Riot",
		ZGameModeId.GangWars => "ZBattle | Gang Wars",
		ZGameModeId.CrisisResponse => "CRISIS RESPONSE",
		ZGameModeId.Defense => dsub == ZDefenseSubMode.Standard ? "ZBattle | HL2 Base Defense" : $"ZBattle | HL2 Base Defense | {DefenseSubModeTitle( dsub )}",
		ZGameModeId.HL2DM => "ZBattle | Half-Life 2 Deathmatch",
		ZGameModeId.Coop => "Homicide | CO-OP",
		ZGameModeId.Pathowogen => "Pathowogen :3",
		ZGameModeId.Superfighters => "Superfighters 3D",
		ZGameModeId.ScugArena => "Slug Arena",
		ZGameModeId.Sandbox => "Sandbox / Practice",
		_ => GameModeTitle( id )
	};

	/// <summary>Exact Z-City skill medal thresholds (vgui/mats_jack_awards/{id}).</summary>
	public static string GetSkillMedal( float skill )
	{
		if ( skill >= 4.6f ) return "pt";
		if ( skill >= 3.7f ) return "au";
		if ( skill >= 2.9f ) return "pd";
		if ( skill >= 2.2f ) return "ir";
		if ( skill >= 1.6f ) return "os";
		if ( skill >= 1.1f ) return "ru";
		if ( skill >= 0.7f ) return "ag";
		if ( skill >= 0.4f ) return "sn";
		if ( skill >= 0.2f ) return "ni";
		return "cu";
	}

	/// <summary>Exact Z-City XP band 1..10 (vgui/mats_jack_awards/{1..10}).</summary>
	public static int GetXpBand( int xp )
	{
		if ( xp >= 15360 ) return 10;
		if ( xp >= 7680 ) return 9;
		if ( xp >= 3840 ) return 8;
		if ( xp >= 1920 ) return 7;
		if ( xp >= 960 ) return 6;
		if ( xp >= 480 ) return 5;
		if ( xp >= 240 ) return 4;
		if ( xp >= 120 ) return 3;
		if ( xp >= 60 ) return 2;
		return 1;
	}

	/// <summary>Maps a weapon to Z-City's 6-column selector slot (0..5).</summary>
	public static int GetDisplaySlot( ZWeaponDef d )
	{
		if ( d is null ) return 0;
		if ( d.Category is ZWeaponCategory.Traitor or ZWeaponCategory.Explosive ) return 5;
		return Math.Clamp( d.Slot, 0, 5 );
	}

	public static string BoneToHitGroupName( string boneName, out ZHitGroup hg )
	{
		if ( string.IsNullOrEmpty( boneName ) ) { hg = ZHitGroup.Chest; return "chest"; }
		var b = boneName.ToLowerInvariant();
		if ( b.Contains( "head" ) ) { hg = ZHitGroup.Head; return "head"; }
		if ( b.Contains( "neck" ) ) { hg = ZHitGroup.Neck; return "neck"; }
		if ( b.Contains( "pelvis" ) ) { hg = ZHitGroup.Pelvis; return "pelvis"; }
		if ( b.Contains( "spine_0" ) || b == "spine" ) { hg = ZHitGroup.Stomach; return "stomach"; }
		if ( b.Contains( "spine" ) || b.Contains( "clavicle" ) ) { hg = ZHitGroup.Chest; return "chest"; }
		if ( b.Contains( "arm" ) || b.Contains( "hand" ) )
		{
			bool left = b.EndsWith( "_l" ) || b.Contains( "_l_" ) || b.Contains( "left" );
			hg = left ? ZHitGroup.LeftArm : ZHitGroup.RightArm;
			return left ? "left arm" : "right arm";
		}
		if ( b.Contains( "leg" ) || b.Contains( "ankle" ) || b.Contains( "foot" ) || b.Contains( "thigh" ) || b.Contains( "calf" ) )
		{
			bool left = b.EndsWith( "_l" ) || b.Contains( "_l_" ) || b.Contains( "left" );
			hg = left ? ZHitGroup.LeftLeg : ZHitGroup.RightLeg;
			return left ? "left leg" : "right leg";
		}
		hg = ZHitGroup.Chest;
		return "chest";
	}

	public static float RagdollDamageBoneMul( ZHitGroup hg ) => hg switch
	{
		ZHitGroup.Head or ZHitGroup.Neck => 2.0f,
		ZHitGroup.LeftArm or ZHitGroup.RightArm or ZHitGroup.LeftLeg or ZHitGroup.RightLeg => 0.25f,
		_ => 1.0f
	};

	public static float RagdollForceBoneMul( ZHitGroup hg ) => hg switch
	{
		ZHitGroup.Head or ZHitGroup.Neck or ZHitGroup.LeftArm or ZHitGroup.RightArm or ZHitGroup.LeftLeg or ZHitGroup.RightLeg => 0.5f,
		_ => 1.0f
	};

	public static string MagCheckPhrase( int clip, int maxClip, bool chambered, bool openBolt = false )
	{
		// Exact homigrad_base/shared.lua:961-967 qualitative mag-check wording & thresholds
		if ( maxClip <= 0 ) return "Empty";
		int total = Math.Max( 0, clip ) + (chambered ? 1 : 0);
		if ( total <= 0 ) return "Empty";
		int clipsize = maxClip + (openBolt ? 0 : 1);
		if ( total > clipsize - (openBolt ? 0 : 1) - 1 ) return "Full";
		if ( total > clipsize / 1.5f ) return "~ Full";
		if ( total > clipsize / 3.5f ) return "~ Half";
		return "~ Almost Empty";
	}

	public static string SafeSound( string path ) => string.IsNullOrEmpty( path ) ? ZSounds.DryFire : path;

	private static bool IsUi2DSound( string path ) =>
		path is ZSounds.UiPress or ZSounds.UiHover or ZSounds.UiDeny or ZSounds.UseFail
			or ZSounds.Flatline or ZSounds.RoleReveal or ZSounds.RoundEnd or ZSounds.Tinnitus or ZSounds.RadioBeep or ZSounds.Heartbeat
		|| path.Contains( "/ui/", StringComparison.OrdinalIgnoreCase );

	public static void PlaySound3D( string path, Vector3 pos, float volume = 1f, float pitch = 1f )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ) return;
		if ( float.IsNaN( volume ) || float.IsInfinity( volume ) || volume <= 0.001f ) return;
		if ( float.IsNaN( pos.x ) || float.IsNaN( pos.y ) || float.IsNaN( pos.z ) ) return;
		if ( float.IsNaN( pitch ) || float.IsInfinity( pitch ) ) pitch = 1f;
		pitch = Math.Clamp( pitch, 0.1f, 4f );

		if ( path == ZSounds.Explosion )
			ZAudioDsp.TriggerExplosionAudioPunch( pos, 420f, Math.Clamp( volume, 0.5f, 1.3f ) );

		if ( path.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
		{
			ZGModContent.TryPlayMountedSound( path, pos, volume, pitch );
			return;
		}
		if ( ZGModContent.TryPlayOverride( path, pos, volume, pitch ) ) return;
		if ( MissingSoundEvents.Contains( path ) ) return;

		// Exact headphones1 (MSA Sordin Supreme) active noise compression & +15 dB reach boost
		// (cl_utility.lua:457-504, sh_armorstuff.lua:554-556: NormalizeSnd={0.75,0.2}, VolumeAdd=0.2, SoundlevelAdd=15)
		bool hasSordin = ZPlayer.Local.IsValid()
			&& (ZPlayer.Local.Organism?.Alive ?? false)
			&& (string.Equals( ZPlayer.Local.Armor?.EarsId, "headphones1", StringComparison.OrdinalIgnoreCase )
				|| (ZPlayer.Local.Armor?.MutesTinnitus == true));
		if ( hasSordin )
		{
			if ( volume > 0.75f )
				volume = 0.2f;
			else
				volume = MathF.Min( volume + 0.2f, 1.0f );
		}

		var handle = Sound.Play( path, pos );
		if ( handle.IsValid() )
		{
			// Explicitly attach local/fallback .sound assets (DefaultMixer=unknown) to Game mixer so ZAudioDsp DSP applies
			var gameMixer = Mixer.FindMixerByName( "Game" );
			if ( gameMixer is not null ) handle.TargetMixer = gameMixer;
			handle.ListenLocal = false;
			handle.SpacialBlend = 1f;
			handle.DistanceAttenuation = true;
			handle.FalloffMode = SoundFalloffMode.Physical;
			handle.Volume = volume;
			handle.Pitch = pitch;
			if ( hasSordin && handle.Distance > 0f )
				handle.Distance *= 1.85f;
			float effDist = handle.Distance > 0f ? handle.Distance : 1800f;
			if ( handle.MinDistance <= 0f )
				handle.MinDistance = Math.Clamp( effDist * 0.045f, 36f, 260f );
			var cam = Game.ActiveScene?.Camera;
			bool pointBlankSelf = cam.IsValid() && pos.DistanceSquared( cam.WorldPosition ) < 48f * 48f;
			handle.Occlusion = !pointBlankSelf;
		}
		else if ( ResourceLibrary.Get<SoundEvent>( path ) is null )
		{
			MissingSoundEvents.Add( path );
		}
	}

	public static bool TryPlayMountedOnMixer( string canonical, Mixer mixer, float volume = 1f, float pitch = 1f )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( canonical ) ) return false;
		if ( float.IsNaN( volume ) || float.IsInfinity( volume ) || volume <= 0.001f ) return false;
		if ( float.IsNaN( pitch ) || float.IsInfinity( pitch ) ) pitch = 1f;
		var sf = ZGModContent.TryGetSoundFile( canonical );
		if ( sf is null ) return false;
		var h = Sound.PlayFile( sf );
		if ( !h.IsValid() ) return false;
		if ( mixer is not null ) h.TargetMixer = mixer;
		h.ListenLocal = true;
		h.Volume = Math.Clamp( volume, 0f, 4f );
		h.Pitch = Math.Clamp( pitch, 0.1f, 4f );
		return true;
	}

	public static void PlayMountedUi( string canonical, float volume = 1f, float pitch = 1f, string fallbackSound = null )
	{
		if ( Application.IsDedicatedServer ) return;
		var uiMixer = Mixer.FindMixerByName( "UI" );
		if ( TryPlayMountedOnMixer( canonical, uiMixer, volume, pitch ) )
			return;
		if ( !string.IsNullOrEmpty( fallbackSound ) )
			PlaySound2D( fallbackSound, volume, pitch );
	}

	public static void PlayNotifyPeep()
	{
		if ( Application.IsDedicatedServer ) return;
		var uiMixer = Mixer.FindMixerByName( "UI" );
		if ( TryPlayMountedOnMixer( "mount://gmod/sound/snd_jack_peep.wav.vsnd", uiMixer, 0.28f, 1.5f ) )
			return;
		PlaySound2D( ZSounds.UiHover, 0.14f, 1.5f );
	}

	public static void PlayChatTalk()
	{
		if ( Application.IsDedicatedServer ) return;
		var uiMixer = Mixer.FindMixerByName( "UI" );
		if ( TryPlayMountedOnMixer( "mount://hl2/sound/common/talk.wav.vsnd", uiMixer, 0.25f, 1.0f ) )
			return;
		if ( TryPlayMountedOnMixer( "mount://gmod/sound/common/talk.wav.vsnd", uiMixer, 0.25f, 1.0f ) )
			return;
		PlaySound2D( ZSounds.UiHover, 0.25f, 1.15f );
	}

	public static void PlayRtvBlip()
	{
		PlayMountedUi( "mount://gmod/sound/buttons/blip1.wav.vsnd", 0.45f, 1.0f, ZSounds.UiPress );
	}

	public static void PlayAppearanceFoley( bool isAccessory )
	{
		if ( Application.IsDedicatedServer ) return;
		float pitch = Game.Random.Float( 0.96f, 1.04f );
		// Exact cl_appearance_editor.lua:546-667: accessories use weapon_draw, clothes/boots/gloves use clothes_generic_foley (#434 #11)
		string clip = isAccessory
			? $"mount://gmod/sound/player/weapon_draw_0{Game.Random.Int( 2, 5 )}.wav.vsnd"
			: $"mount://gmod/sound/player/clothes_generic_foley_0{Game.Random.Int( 1, 5 )}.wav.vsnd";
		PlayMountedUi( clip, 0.48f, pitch, ZSounds.UiHover );
	}

	/// <summary>
	/// Visceral multi-layer melee &amp; fist impact audio (BUG 6 overhaul + Wave 2 gain rebalance #434 #7):
	/// resolves weapon-specific SoundScript/WAV with randomized pools + meaty flesh/blade/blunt secondary layer
	/// + bone crack on heavy/headshots + non-Sordin-crushed close tactile thump for attacker/victim (combined peak <= 1.25f).
	/// </summary>
	public static void PlayMeleeImpactLayered( Vector3 pos, bool isFlesh, bool isBlunt, bool isHeavy,
		bool isHeadshot = false, bool isBlocked = false, string primaryRawSound = null, float volume = 1f )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !float.IsFinite( pos.x ) || !float.IsFinite( pos.y ) || !float.IsFinite( pos.z ) ) return;
		if ( !float.IsFinite( volume ) || volume <= 0.01f ) volume = 1f;
		volume = Math.Clamp( volume, 0.1f, 1.0f );

		float pitch = Game.Random.Float( 0.93f, 1.06f );
		bool playedPrimary = false;

		// Layer 1: weapon-specific SoundScript or raw GMod path (randomized across SoundScript pools!)
		if ( !string.IsNullOrWhiteSpace( primaryRawSound ) )
			playedPrimary = ZGModContent.TryPlaySoundScript( primaryRawSound, pos, Math.Clamp( volume * 0.78f, 0.2f, 0.82f ), pitch, 1500f );

		// Layer 2: balanced meat/blade/blunt/guard/world impact punch + guaranteed fallback (rebalanced to avoid clipping)
		if ( isFlesh )
		{
			if ( isBlocked )
			{
				if ( !playedPrimary )
					playedPrimary = ZGModContent.TryPlaySoundScript( "Flesh.ImpactSoft", pos, Math.Clamp( volume * 0.72f, 0.2f, 0.76f ), pitch, 1200f );
				ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/player/clothes_generic_foley_0{Game.Random.Int( 1, 5 )}.wav.vsnd", pos, volume * 0.48f, Game.Random.Float( 0.90f, 1.08f ), 900f );
			}
			else if ( isBlunt )
			{
				if ( !playedPrimary )
				{
					string bluntClip = $"mount://gmod/sound/weapons/melee/blunt_heavy{Game.Random.Int( 1, 6 )}.wav.vsnd";
					playedPrimary = ZGModContent.TryPlayMountedSound( bluntClip, pos, Math.Clamp( volume * 0.78f, 0.2f, 0.82f ), pitch, 1500f )
						|| ZGModContent.TryPlaySoundScript( "Flesh.ImpactHard", pos, Math.Clamp( volume * 0.78f, 0.2f, 0.82f ), pitch, 1400f );
				}
				// Meaty body thud underneath blunt impacts so hits never feel hollow
				ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/physics/body/body_medium_impact_hard{Game.Random.Int( 1, 6 )}.wav.vsnd",
					pos, Math.Clamp( volume * (isHeavy ? 0.60f : 0.52f), 0.15f, 0.65f ), Game.Random.Float( 0.80f, 0.94f ), 1400f );
				if ( isHeavy || isHeadshot )
				{
					ZGModContent.PlayRandomMountedSound( ZGModAssets.BoneCracks, pos, Math.Clamp( volume * 0.56f, 0.15f, 0.62f ), Game.Random.Float( 0.90f, 1.06f ), 1300f );
					ZGModContent.TryPlayMountedSound( $"mount://hl2/sound/physics/body/body_medium_break{Game.Random.Int( 2, 4 )}.wav.vsnd",
						pos, Math.Clamp( volume * 0.45f, 0.15f, 0.50f ), Game.Random.Float( 0.92f, 1.06f ), 1200f );
				}
			}
			else
			{
				if ( !playedPrimary )
				{
					string slashClip = isHeavy ? "mount://gmod/sound/snd_jack_hmcd_knifestab.wav.vsnd" : "mount://gmod/sound/snd_jack_hmcd_knifehit.wav.vsnd";
					playedPrimary = ZGModContent.TryPlayMountedSound( slashClip, pos, Math.Clamp( volume * 0.78f, 0.2f, 0.82f ), pitch, 1400f )
						|| ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/pwb/weapons/knife/hit{Game.Random.Int( 1, 4 )}.wav.vsnd", pos, Math.Clamp( volume * 0.78f, 0.2f, 0.82f ), pitch, 1400f );
				}
				// Wet blade rip + crisp flesh impact layer
				string wetLayer = Game.Random.Int( 0, 1 ) == 0
					? "mount://gmod/sound/snd_jack_hmcd_slash.wav.vsnd"
					: $"mount://gmod/sound/physics/flesh/flesh_impact_hard{Game.Random.Int( 1, 6 )}.wav.vsnd";
				ZGModContent.TryPlayMountedSound( wetLayer, pos, Math.Clamp( volume * 0.58f, 0.15f, 0.62f ), Game.Random.Float( 0.94f, 1.08f ), 1300f );
				if ( isHeavy || isHeadshot )
					ZGModContent.PlayRandomMountedSound( ZGModAssets.BoneCracks, pos, Math.Clamp( volume * 0.54f, 0.15f, 0.58f ), Game.Random.Float( 0.94f, 1.10f ), 1200f );
			}

			if ( !playedPrimary )
				PlaySound3D( isBlunt ? ZSounds.CrowbarHit : ZSounds.MeleeFlesh, pos, Math.Clamp( volume * 0.80f, 0.2f, 0.85f ), pitch );
		}
		else
		{
			if ( !playedPrimary )
				playedPrimary = ZGModContent.TryPlaySoundScript( isBlunt ? "Canister.ImpactHard" : "Concrete.ImpactHard", pos, Math.Clamp( volume * 0.74f, 0.2f, 0.78f ), pitch, 1300f );
			ZGModContent.TryPlayMountedSound( $"mount://gmod/sound/weapons/tfa/melee_hit_world{Game.Random.Int( 1, 3 )}.wav.vsnd",
				pos, Math.Clamp( volume * (isHeavy ? 0.56f : 0.48f), 0.15f, 0.60f ), Game.Random.Float( 0.92f, 1.06f ), 1200f );
			if ( !playedPrimary )
				PlaySound3D( isBlunt ? ZSounds.CrowbarHit : ZSounds.ImpactConcrete, pos, Math.Clamp( volume * 0.76f, 0.2f, 0.80f ), pitch );
		}

		// Layer 3: point-blank tactile punch ONLY for direct combat participants (<= 64 HU) so nearby bystanders preserve 3D directionality
		var scene = Game.ActiveScene;
		Vector3 listenerPos = scene.IsValid() && scene.Camera.IsValid()
			? scene.Camera.WorldPosition
			: (ZPlayer.Local.IsValid() ? ZPlayer.Local.GetEyeTransform().Position : pos + Vector3.Up * 9999f);
		if ( listenerPos.Distance( pos ) <= 64f )
		{
			float punchVol = isBlocked ? 0.18f : (isFlesh ? (isHeavy || isHeadshot ? 0.34f : 0.26f) : (isHeavy ? 0.24f : 0.18f));
			string tactileClip = isFlesh
				? (isBlunt
					? $"mount://gmod/sound/weapons/melee/blunt_heavy{Game.Random.Int( 1, 6 )}.wav.vsnd"
					: "mount://gmod/sound/snd_jack_hmcd_knifestab.wav.vsnd")
				: $"mount://gmod/sound/weapons/tfa/melee_hit_world{Game.Random.Int( 1, 3 )}.wav.vsnd";
			PlayMountedUi( tactileClip, punchVol * Math.Clamp( volume, 0.5f, 1.0f ), Game.Random.Float( 0.84f, 0.96f ) );
		}
	}

	public static void PlaySound2D( string path, float volume = 1f, float pitch = 1f )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( path ) ) return;
		if ( float.IsNaN( volume ) || float.IsInfinity( volume ) || volume <= 0.001f ) return;
		if ( float.IsNaN( pitch ) || float.IsInfinity( pitch ) ) pitch = 1f;
		pitch = Math.Clamp( pitch, 0.1f, 4f );

		bool isUi = IsUi2DSound( path );
		var uiMixer = isUi ? Mixer.FindMixerByName( "UI" ) : null;

		if ( path.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( isUi && TryPlayMountedOnMixer( path, uiMixer, volume, pitch ) )
				return;
			ZGModContent.TryPlayMountedSound( path, null, volume, pitch );
			return;
		}
		if ( isUi && ZGModAssets.SoundOverrides.TryGetValue( path, out var ovr ) && TryPlayMountedOnMixer( ovr, uiMixer, volume, pitch ) )
			return;
		if ( !isUi && ZGModContent.TryPlayOverride( path, null, volume, pitch ) ) return;
		if ( MissingSoundEvents.Contains( path ) ) return;

		var handle = uiMixer is not null ? Sound.Play( path, uiMixer ) : Sound.Play( path );
		if ( handle.IsValid() )
		{
			handle.Volume = volume;
			handle.Pitch = pitch;
			handle.ListenLocal = true;
		}
		else if ( ResourceLibrary.Get<SoundEvent>( path ) is null )
		{
			MissingSoundEvents.Add( path );
		}
	}

	public static bool CanDamage( ZTeam a, ZTeam b, ZGameModeId mode )
	{
		// Z-City allows friendly fire (true Homigrad realism!), tracked by guilt/karma in ZGameManager.
		return true;
	}

	public static bool AreEnemies( ZTeam a, ZTeam b, ZRole roleA, ZRole roleB, ZGameModeId mode )
	{
		if ( mode is ZGameModeId.DM or ZGameModeId.Superfighters or ZGameModeId.ScugArena ) return true;
		if ( mode == ZGameModeId.Sandbox ) return false;
		if ( a == ZTeam.None || b == ZTeam.None || a == ZTeam.Neutral || b == ZTeam.Neutral ) return false;
		if ( mode is ZGameModeId.Homicide or ZGameModeId.HomicideFear )
		{
			bool aBad = a == ZTeam.Traitor;
			bool bBad = b == ZTeam.Traitor;
			return aBad != bBad;
		}
		return a != b;
	}
}
