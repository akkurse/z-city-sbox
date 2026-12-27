namespace ZCity;

public enum ZArmorHitResult
{
	None,
	Stopped,
	Penetrated
}

public sealed class ZEquippedArmor
{
	public string ArmorId;
	public float Durability;
	public ZArmorDef Def => ZArmorDatabase.Get( ArmorId );
}

/// <summary>
/// Manages equipped helmets, masks, gasmasks, NVG, earpro, ballistic vests, and backpacks.
/// Evaluates ballistic plate durability & penetration per Z-City's equipment_system.
/// </summary>
public sealed partial class ZArmorManager : Component
{
	[Sync( SyncFlags.FromHost )] public string HeadId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public float HeadDur { get; set; }
	[Sync( SyncFlags.FromHost )] public string FaceId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public float FaceDur { get; set; }
	[Sync( SyncFlags.FromHost )] public string EyesId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public float EyesDur { get; set; }
	[Sync( SyncFlags.FromHost )] public string EarsId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public float EarsDur { get; set; }
	[Sync( SyncFlags.FromHost )] public string TorsoId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public float TorsoDur { get; set; }
	[Sync( SyncFlags.FromHost )] public string BackpackId { get; set; } = "";
	[Sync( SyncFlags.FromHost )] public float BackpackDur { get; set; }
	[Sync( SyncFlags.FromHost )] public bool NvgActive { get; set; }
	[Sync( SyncFlags.FromHost )] public bool FaceVomited { get; set; }
	[Sync( SyncFlags.FromHost )] public int ArmorRevision { get; set; }

	private const string SndNvgEquipOn = "mount://gmod/sound/snds_jack_gmod/equip2.wav.vsnd";
	private const string SndNvgEquipOff = "mount://gmod/sound/snds_jack_gmod/equip1.wav.vsnd";
	private const string SndVisorShatter = "mount://gmod/sound/physics/glass/glass_sheet_break1.wav.vsnd";

	private float _nextDropTime;
	private float _nextNvgToggle;
	private int _nvgFlipSeq;

	public ZArmorDef Head => ZArmorDatabase.Get( HeadId );
	public ZArmorDef Face => ZArmorDatabase.Get( FaceId );
	public ZArmorDef Eyes => ZArmorDatabase.Get( EyesId );
	public ZArmorDef Ears => ZArmorDatabase.Get( EarsId );
	public ZArmorDef Torso => ZArmorDatabase.Get( TorsoId );
	public ZArmorDef Backpack => ZArmorDatabase.Get( BackpackId );

	public bool HasHelmet => Head is not null;
	public bool HasGasMask => Face?.HasGasMaskOverlay ?? false;
	public bool HasVisor => (Head?.HasVisorOverlay ?? false) || (Face?.HasVisorOverlay ?? false);
	public bool BlocksGas => (Face?.BlocksGas ?? false) || (Head?.BlocksGas ?? false);
	public bool HidesIdentity => (Head?.HidesIdentity ?? false) || (Face?.HidesIdentity ?? false);
	public bool HasNvg => Eyes?.IsNvg ?? false;
	public bool MutesTinnitus => Ears?.MutesTinnitus ?? false;

	private ZPlayer _cachedPlayer;
	public ZPlayer Player => _cachedPlayer.IsValid() ? _cachedPlayer : (_cachedPlayer = GetComponent<ZPlayer>());

	[Rpc.Broadcast]
	private void BroadcastArmorSoundRpc( string canonicalPath, Vector3 pos, float vol, float pitch, string fallbackEvent )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !string.IsNullOrEmpty( canonicalPath ) && ZGModContent.TryPlayMountedSound( canonicalPath, pos, vol, pitch, 1400f ) )
			return;
		if ( !string.IsNullOrEmpty( fallbackEvent ) )
			ZMath.PlaySound3D( fallbackEvent, pos, vol, pitch );
	}

	private Vector3 SoundPos => Player is not null ? Player.GetEyeTransform().Position : WorldPosition + Vector3.Up * 56f;

	public string GetSlotId( ZArmorSlot slot ) => slot switch
	{
		ZArmorSlot.Head => HeadId,
		ZArmorSlot.Face => FaceId,
		ZArmorSlot.Eyes => EyesId,
		ZArmorSlot.Ears => EarsId,
		ZArmorSlot.Torso => TorsoId,
		ZArmorSlot.Backpack => BackpackId,
		_ => ""
	};

	public float GetSlotDur( ZArmorSlot slot ) => slot switch
	{
		ZArmorSlot.Head => HeadDur,
		ZArmorSlot.Face => FaceDur,
		ZArmorSlot.Eyes => EyesDur,
		ZArmorSlot.Ears => EarsDur,
		ZArmorSlot.Torso => TorsoDur,
		ZArmorSlot.Backpack => BackpackDur,
		_ => 0f
	};

	public float TotalWeight()
	{
		float w = 0f;
		if ( Head is not null ) w += Head.Weight;
		if ( Face is not null ) w += Face.Weight;
		if ( Eyes is not null ) w += Eyes.Weight;
		if ( Ears is not null ) w += Ears.Weight;
		if ( Torso is not null ) w += Torso.Weight;
		if ( Backpack is not null ) w += Backpack.Weight;
		return w;
	}

	public IEnumerable<(ZArmorSlot Slot, ZArmorDef Def, float Dur)> GetEquipped()
	{
		foreach ( ZArmorSlot s in Enum.GetValues<ZArmorSlot>() )
		{
			var d = ZArmorDatabase.Get( GetSlotId( s ) );
			if ( d is not null ) yield return (s, d, GetSlotDur( s ));
		}
	}

}
