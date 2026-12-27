namespace ZCity;

/// <summary>
/// Spectator camera for dead or spectating players (FreeCam, Chase, FirstPerson).
/// Controls: LMB next player, RMB prev player, R/X cycle mode, MouseWheel chase distance,
/// WASD + Space/Ctrl fly in FreeCam, Space respawn (Sandbox/DM), E possess ally bot (Co-op).
/// </summary>
public sealed class ZSpectator : Component
{
	public static ZSpectator Local { get; private set; }
	/// <summary>Alive player currently being spectated in 1P by the local client (for head/headgear hiding).</summary>
	public static ZPlayer LocalFirstPersonTarget { get; private set; }
	/// <summary>Corpse currently viewed in 1P death-cam by the local client (for head/headgear hiding unless HeadExploded).</summary>
	public static ZCorpse LocalFirstPersonDeathCorpse { get; private set; }

	[Sync( SyncFlags.FromHost )] public Guid DeathCorpseId { get; set; }
	[Sync( SyncFlags.FromHost )] public float DeathCameraUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float DeathCameraDuration { get; set; } = 5f;

	public ZSpectatorMode Mode { get; private set; } = ZSpectatorMode.FreeCam;
	public string TargetName { get; private set; } = "";
	public string TargetDisplayName { get; private set; } = "";
	public string TargetRpName { get; private set; } = "";
	public ZPlayer TargetPlayer => _targetPlayer;
	public bool IsDeathCameraActive => _deathCamActive && !_deathCamSkipped && Time.Now < _deathCamUntil && (_deathCorpse.IsValid() || DeathCorpseId != Guid.Empty);

	private Angles _angles;
	private Vector3 _camPos;
	private Rotation _camRot = Rotation.Identity;
	private bool _hasCamState;
	private Vector3 _freeVelocity;
	private float _chaseDistance = 115f;
	private ZPlayer _targetPlayer;
	private int _targetIndex;
	private float _bornAt;
	private float _nextRespawnReq;
	private bool _wasChatOpen;
	private float _chatClosedAt = -10f;
	private float _wheelGraceUntil;
	private ZTimeOfDay? _appliedTod;

	// 5s 1P/3P death ragdoll camera state (cl_fake.lua:224-231, 327-359)
	private ZCorpse _deathCorpse;
	private bool _deathCamActive;
	private bool _deathCamSkipped;
	private float _deathCamUntil;
	private Rotation _deathInitialRot = Rotation.Identity;
	private float _deathEyeBlend;

	protected override void OnStart()
	{
		// Host: ensure only one spectator exists per owner
		if ( Networking.IsHost && Network.Owner is not null && Scene.IsValid() )
		{
			foreach ( var other in Scene.GetAllComponents<ZSpectator>().ToArray() )
			{
				if ( other.IsValid() && other != this && other.Network.Owner == Network.Owner )
					other.GameObject.Destroy();
			}
		}

		if ( IsProxy ) return;
		Local = this;
		_bornAt = Time.Now;

		// Clear any lingering living-player HUD/menu prompts on entering spectator
		ZPlayer.RadialMenuOpen = false;
		ZPlayer.InventoryMenuOpen = false;
		ZPlayer.LootMenuOpen = false;
		ZPlayer.LootingIsBody = false;
		ZPlayer.TraitorPanelOpen = false;
		ZPlayer.LootingTarget = null;
		ZPlayer.LootingItems.Clear();
		ZPlayer.LootingTitle = "";
		ZPlayer.ActiveBombKeypad = null;
		ZPlayer.CurrentInteractHint = "";
		ZPlayer.CurrentTargetName = "";
		ZPlayer.AbilityPrompt = "";
		ZPlayer.AbilityProgress = 0f;
		ZPlayer.FearBlackoutUntil = 0f;
		_wasChatOpen = ZPlayer.ChatInputOpen;

		if ( Scene.IsValid() && Scene.Camera.IsValid() )
		{
			var cam = Scene.Camera;
			_camPos = cam.WorldPosition;
			var initAng = ZMath.NormalizeAngles( cam.WorldRotation.Angles() );
			_angles = new Angles( initAng.pitch.Clamp( -88f, 88f ), initAng.yaw, 0f );
			_camRot = _angles.ToRotation();
			_deathInitialRot = cam.WorldRotation;
			_hasCamState = true;
			WorldPosition = _camPos;
			ResetCameraPostProcessing( cam );
			ApplySpectatorTonemapping( cam );
		}
		else
		{
			_camPos = WorldPosition;
			_angles = Angles.Zero;
			_camRot = Rotation.Identity;
			_deathInitialRot = Rotation.Identity;
			_hasCamState = true;
		}

		TryInitDeathCamera();
	}

	private void TryInitDeathCamera()
	{
		if ( _deathCamSkipped || !Scene.IsValid() ) return;

		float dur = Math.Clamp( DeathCameraDuration > 0.1f ? DeathCameraDuration : 5f, 0.5f, 30f );
		if ( DeathCorpseId != Guid.Empty && (DeathCameraUntil > 0f || DeathCameraDuration > 0f) )
		{
			_deathCorpse = Scene.Directory.FindByGuid( DeathCorpseId )?.GetComponent<ZCorpse>();
			_deathCamActive = true;
			_deathCamUntil = Time.Now + dur;
			_deathEyeBlend = 0f;
			return;
		}

		// Fallback if HandleDeath spawned corpse without populating DeathCorpseId (skip for voluntary spectators)
		if ( ZPlayerData.Local?.IsSpectator == true ) return;
		string localRp = ZPlayerData.Local?.RpName ?? "";
		ZCorpse best = null;
		float bestDist = 128f;
		foreach ( var c in Scene.GetAllComponents<ZCorpse>() )
		{
			if ( !c.IsValid() ) continue;
			if ( c.DeathTime > 0f && MathF.Abs( Time.Now - c.DeathTime ) > 2.0f ) continue;
			float d = c.GetCenter().Distance( _camPos );
			if ( d >= bestDist ) continue;
			if ( !string.IsNullOrEmpty( localRp ) && string.Equals( c.RpName, localRp, StringComparison.OrdinalIgnoreCase ) )
			{
				best = c;
				bestDist = d;
				break;
			}
			best = c;
			bestDist = d;
		}

		if ( best.IsValid() )
		{
			_deathCorpse = best;
			_deathCamActive = true;
			_deathCamUntil = Time.Now + 5f;
			_deathEyeBlend = 0f;
		}
	}

	private void ExitDeathCamera()
	{
		if ( !_deathCamActive && !_deathCorpse.IsValid() && LocalFirstPersonDeathCorpse is null ) return;
		_deathCamActive = false;
		_deathCamSkipped = true;
		_deathCorpse = null;
		LocalFirstPersonDeathCorpse = null;
		WorldPosition = _camPos;
		var curAng = ZMath.NormalizeAngles( _camRot.Angles() );
		_angles = new Angles( curAng.pitch.Clamp( -88f, 88f ), curAng.yaw, 0f );
		_freeVelocity = Vector3.Zero;
	}

	private static void ResetCameraPostProcessing( CameraComponent cam )
	{
		if ( !cam.IsValid() ) return;

		var ca = cam.GetComponent<ColorAdjustments>( true );
		if ( ca.IsValid() )
		{
			ca.Saturation = 1f;
			ca.Brightness = 1f;
			ca.Contrast = 1f;
			ca.HueRotate = 0f;
			ca.Blend = 0f;
			ca.Enabled = false;
		}
		var vig = cam.GetComponent<Vignette>( true );
		if ( vig.IsValid() )
		{
			vig.Intensity = 0f;
			vig.Enabled = false;
		}
		var blur = cam.GetComponent<Blur>( true );
		if ( blur.IsValid() ) { blur.Size = 0f; blur.Enabled = false; }
		var chrom = cam.GetComponent<ChromaticAberration>( true );
		if ( chrom.IsValid() ) { chrom.Scale = 0f; chrom.Enabled = false; }
		var grain = cam.GetComponent<FilmGrain>( true );
		if ( grain.IsValid() ) { grain.Intensity = 0f; grain.Enabled = false; }
		var sharpen = cam.GetComponent<Sharpen>( true );
		if ( sharpen.IsValid() ) { sharpen.Scale = 0f; sharpen.Enabled = false; }
		var bloom = cam.GetComponent<Bloom>( true );
		if ( bloom.IsValid() ) bloom.Enabled = false;
		var nvgSpot = cam.GameObject?.GetComponent<SpotLight>( true );
		if ( nvgSpot.IsValid() ) nvgSpot.Enabled = false;
	}

	private void ApplySpectatorTonemapping( CameraComponent cam )
	{
		if ( !cam.IsValid() ) return;
		var tod = ZGameManager.Current?.TimeOfDay ?? ZTimeOfDay.OvercastDay;
		var tm = cam.GetComponent<Tonemapping>( true ) ?? cam.AddComponent<Tonemapping>();
		tm.Enabled = true;
		tm.Mode = Tonemapping.TonemappingMode.ACES;
		tm.AutoExposureEnabled = true;

		switch ( tod )
		{
			case ZTimeOfDay.OvercastDay:
				tm.MinimumExposure = 0.55f;
				tm.MaximumExposure = 1.65f;
				tm.ExposureCompensation = 0.0f;
				tm.Rate = 2.0f;
				break;
			case ZTimeOfDay.Night:
				tm.MinimumExposure = 0.70f;
				tm.MaximumExposure = 1.25f;
				tm.ExposureCompensation = -0.15f;
				tm.Rate = 1.5f;
				break;
			case ZTimeOfDay.DarkFog:
				tm.MinimumExposure = 0.80f;
				tm.MaximumExposure = 1.05f;
				tm.ExposureCompensation = -0.25f;
				tm.Rate = 1.2f;
				break;
			default: // Dusk / Sunrise
				tm.MinimumExposure = 0.60f;
				tm.MaximumExposure = 1.55f;
				tm.ExposureCompensation = -0.05f;
				tm.Rate = 2.0f;
				break;
		}
		_appliedTod = tod;
	}

	protected override void OnDestroy()
	{
		_targetPlayer = null;
		_deathCorpse = null;
		TargetName = "";
		TargetDisplayName = "";
		TargetRpName = "";
		if ( Local == this || !Local.IsValid() )
		{
			Local = null;
			LocalFirstPersonTarget = null;
			LocalFirstPersonDeathCorpse = null;
			if ( !ZPlayer.AnyMenuOpen && !ZPlayer.RoundEndMenuOpen && !ZScoreboard.IsOpen )
				Mouse.Visibility = MouseVisibility.Auto;
		}
	}

	protected override void OnUpdate()
	{
		// Host self-cleanup: destroy orphaned spectator as soon as its owner has an alive ZPlayer
		if ( Networking.IsHost && Network.Owner is not null )
		{
			var pd = ZPlayerData.For( Network.Owner );
			if ( pd.IsValid() && pd.ActivePlayer.IsValid() && pd.ActivePlayer.Organism is { Alive: true } )
			{
				GameObject.Destroy();
				return;
			}
		}

		if ( IsProxy ) return;

		// If local player already respawned before network destroy arrived, release HUD/camera cleanly
		if ( ZPlayer.Local.IsValid() && ZPlayer.Local.Organism is { Alive: true } )
		{
			if ( Local == this )
			{
				Local = null;
				LocalFirstPersonTarget = null;
				LocalFirstPersonDeathCorpse = null;
			}
			return;
		}

		// Track chat close timestamp to prevent Enter submit from immediately reopening chat
		if ( _wasChatOpen && !ZPlayer.ChatInputOpen )
			_chatClosedAt = Time.Now;
		_wasChatOpen = ZPlayer.ChatInputOpen;

		bool textEntryFocused = Sandbox.UI.InputFocus.Current is Sandbox.UI.TextEntry
			|| Sandbox.UI.InputFocus.Next is Sandbox.UI.TextEntry;

		if ( ZKeybinds.Pressed( "GameMenu" ) && !ZPlayer.ChatInputOpen && !textEntryFocused && !ZPlayer.RtvMenuOpen && !ZPlayer.ActiveBombKeypad.IsValid() )
			ZPlayer.GameMenuOpen = !ZPlayer.GameMenuOpen;

		if ( ZKeybinds.Pressed( "Chat" ) && !ZPlayer.AnyMenuOpen && !textEntryFocused && Time.Now - _chatClosedAt > 0.15f )
			ZPlayer.ChatInputOpen = true;

		if ( ZKeybinds.Pressed( "TraitorPanel" ) && !ZPlayer.AnyMenuOpen && !ZPlayer.RoundEndMenuOpen && !textEntryFocused && ZPlayerData.Local?.Role == ZRole.Traitor )
			ZPlayer.TraitorPanelOpen = !ZPlayer.TraitorPanelOpen;

		if ( Input.EscapePressed && !ZKeybinds.SuppressHotkeysNow )
		{
			if ( ZPlayer.GameMenuOpen && !ZPlayer.ChatInputOpen && textEntryFocused )
			{
				Sandbox.UI.InputFocus.Clear();
			}
			else if ( ZPlayer.AnyMenuOpen || ZPlayer.TraitorPanelOpen )
			{
				ZPlayer.GameMenuOpen = ZPlayer.ChatInputOpen = ZPlayer.InventoryMenuOpen = ZPlayer.LootMenuOpen = ZPlayer.RadialMenuOpen = ZPlayer.RtvMenuOpen = ZPlayer.TraitorPanelOpen = false;
				ZPlayer.LootingIsBody = false;
				ZPlayer.LootingTarget = null;
				ZPlayer.LootingItems.Clear();
				ZPlayer.LootingTitle = "";
				ZPlayer.ActiveBombKeypad = null;
			}
		}

		bool uiBlocksInput = ZPlayer.AnyMenuOpen || ZPlayer.RoundEndMenuOpen || ZScoreboard.IsOpen;
		Mouse.Visibility = (uiBlocksInput || ZKeybinds.Down( "Score" )) ? MouseVisibility.Visible : MouseVisibility.Auto;

		if ( uiBlocksInput )
		{
			_wheelGraceUntil = Time.Now + 0.08f;
			return;
		}

		_angles += Input.AnalogLook;
		_angles.pitch = _angles.pitch.Clamp( -88f, 88f );
		_angles.yaw = ZMath.NormalizeAngle( _angles.yaw );
		_angles.roll = 0f;

		// Teamkill Forgive prompt while dead/spectating (cl_guilt.lua:89)
		if ( ZKeybinds.Pressed( "Flashlight" ) && ZPlayerData.Local.IsValid() && ZPlayerData.Local.ForgivePromptUntil > Time.Now )
		{
			RequestForgiveTkRpc();
		}

		// 5s death ragdoll camera: skip early on Reload / LMB / RMB / View (cl_fake.lua:227)
		if ( IsDeathCameraActive )
		{
			if ( ZKeybinds.Pressed( "Reload" ) || Input.Pressed( "attack1" ) || Input.Pressed( "attack2" ) || ZKeybinds.Pressed( "View" ) )
				ExitDeathCamera();
		}
		else
		{
			if ( Input.Pressed( "attack1" ) )
			{
				CycleTarget( +1 );
			}
			if ( Input.Pressed( "attack2" ) )
			{
				CycleTarget( -1 );
			}
			if ( ZKeybinds.Pressed( "Reload" ) || ZKeybinds.Pressed( "View" ) )
			{
				CycleMode();
			}

			// Chase orbit zoom via unified mouse wheel (Input.MouseWheel.y with SlotPrev/SlotNext fallback)
			if ( Mode == ZSpectatorMode.Chase && Time.Now >= _wheelGraceUntil )
			{
				float wheel = MathF.Abs( Input.MouseWheel.y ) > 0.01f
					? Input.MouseWheel.y
					: (Input.Pressed( "SlotPrev" ) ? 1f : Input.Pressed( "SlotNext" ) ? -1f : 0f);
				if ( MathF.Abs( wheel ) > 0.01f )
					_chaseDistance = Math.Clamp( _chaseDistance - wheel * 15f, 55f, 220f );
			}
		}

		// Instant respawn request in Sandbox / DM / Waiting (skip if player intentionally chose Spectator role)
		bool voluntarySpec = ZPlayerData.Local?.IsSpectator == true;
		if ( !voluntarySpec && Input.Pressed( "Jump" ) && Time.Now - _bornAt > 1.5f && Time.Now >= _nextRespawnReq )
		{
			_nextRespawnReq = Time.Now + 0.6f;
			ZGameManager.Current?.RequestRespawnRpc();
		}

		// CO-OP: possess nearest alive ally Rebel bot (max 3 per round)
		if ( Input.Pressed( "Use" ) && ZGameManager.Current?.ModeId == ZGameModeId.Coop )
			ZGameManager.Current.RequestPossessAllyBotRpc( WorldPosition );
	}

	[Rpc.Host]
	private void RequestForgiveTkRpc()
	{
		if ( !Networking.IsHost ) return;
		var caller = Rpc.Caller ?? Network.Owner;
		if ( caller is null ) return;
		var pd = ZPlayerData.For( caller );
		if ( pd.IsValid() )
			ZGameManager.Current?.ForgiveTeamkill( pd );
	}

	private List<ZPlayer> GetAliveTargets()
	{
		if ( !Scene.IsValid() ) return new();
		return Scene.GetAllComponents<ZPlayer>()
			.Where( p => p.IsValid() && p.Organism.IsValid() && p.Organism.Alive )
			.OrderBy( p => p.GameObject.Id )
			.ToList();
	}

	private void CycleTarget( int delta )
	{
		var alive = GetAliveTargets();
		if ( alive.Count == 0 )
		{
			Mode = ZSpectatorMode.FreeCam;
			_targetPlayer = null;
			TargetName = "";
			TargetDisplayName = "";
			TargetRpName = "";
			return;
		}

		if ( Mode == ZSpectatorMode.FreeCam )
		{
			Mode = ZSpectatorMode.Chase;
			_targetIndex = ((_targetIndex % alive.Count) + alive.Count) % alive.Count;
			_targetPlayer = alive[_targetIndex];
			return;
		}

		int curIdx = _targetPlayer.IsValid() ? alive.IndexOf( _targetPlayer ) : _targetIndex;
		if ( curIdx < 0 ) curIdx = 0;
		_targetIndex = ((curIdx + delta) % alive.Count + alive.Count) % alive.Count;
		_targetPlayer = alive[_targetIndex];
	}

	private void CycleMode()
	{
		var alive = GetAliveTargets();
		if ( alive.Count == 0 )
		{
			Mode = ZSpectatorMode.FreeCam;
			_targetPlayer = null;
			TargetName = "";
			TargetDisplayName = "";
			TargetRpName = "";
			return;
		}

		var prevMode = Mode;
		Mode = (ZSpectatorMode)(((int)Mode + 1) % 3);

		if ( Mode == ZSpectatorMode.FreeCam )
		{
			// Preserve current camera view seamlessly when entering FreeCam
			WorldPosition = _camPos;
			var curAng = ZMath.NormalizeAngles( _camRot.Angles() );
			_angles = new Angles( curAng.pitch.Clamp( -88f, 88f ), curAng.yaw, 0f );
			_freeVelocity = Vector3.Zero;
			TargetName = "";
			TargetDisplayName = "";
			TargetRpName = "";
		}
		else if ( prevMode == ZSpectatorMode.FreeCam && !_targetPlayer.IsValid() )
		{
			_targetIndex = ((_targetIndex % alive.Count) + alive.Count) % alive.Count;
			_targetPlayer = alive[_targetIndex];
		}
	}

	protected override void OnPreRender()
	{
		if ( IsProxy ) return;
		if ( ZPlayer.Local.IsValid() && ZPlayer.Local.Organism is { Alive: true } ) return;
		if ( !Scene.IsValid() ) return;
		var cam = Scene.Camera;
		if ( !cam.IsValid() ) return;

		var curTod = ZGameManager.Current?.TimeOfDay ?? ZTimeOfDay.OvercastDay;
		if ( _appliedTod != curTod )
			ApplySpectatorTonemapping( cam );

		float dt = Math.Clamp( Time.Delta, 0.001f, 0.05f );

		// Catch late-arriving synced DeathCorpseId on remote clients
		if ( !_deathCamActive && !_deathCamSkipped && DeathCorpseId != Guid.Empty && (DeathCameraUntil > 0f || DeathCameraDuration > 0f) )
			TryInitDeathCamera();

		// 5s 1P/3P Death Ragdoll Camera phase (cl_fake.lua:224-231, 327-359)
		if ( _deathCamActive && !_deathCamSkipped )
		{
			if ( !_deathCorpse.IsValid() && DeathCorpseId != Guid.Empty && Time.Now < _deathCamUntil )
				_deathCorpse = Scene.Directory.FindByGuid( DeathCorpseId )?.GetComponent<ZCorpse>();

			if ( Time.Now >= _deathCamUntil || (!_deathCorpse.IsValid() && Time.Now - _bornAt > 0.75f) )
			{
				ExitDeathCamera();
			}
			else if ( _deathCorpse.IsValid() )
			{
				LocalFirstPersonTarget = null;
				TargetName = "";
				TargetDisplayName = "";
				TargetRpName = "";

				var neckPos = _deathCorpse.GetNeckTransform().Position;
				if ( ZConVars.FirstPersonDeath )
				{
					LocalFirstPersonDeathCorpse = _deathCorpse;
					TryGetCorpseEyesTransform( _deathCorpse, out var eyesTx );
					var wallTr = Scene.Trace.Ray( neckPos, eyesTx.Position )
						.Radius( 2.0f )
						.IgnoreGameObjectHierarchy( _deathCorpse.GameObject )
						.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" ).Run();
					if ( wallTr.StartedSolid )
					{
						var torsoPos = _deathCorpse.GetCenter();
						var rescueTr = Scene.Trace.Ray( torsoPos, eyesTx.Position )
							.Radius( 2.0f )
							.IgnoreGameObjectHierarchy( _deathCorpse.GameObject )
							.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" ).Run();
						if ( !rescueTr.StartedSolid )
						{
							_camPos = rescueTr.Hit ? rescueTr.EndPosition : eyesTx.Position;
						}
						else
						{
							var upTr = Scene.Trace.Ray( eyesTx.Position + Vector3.Up * 6f, eyesTx.Position )
								.Radius( 1.5f )
								.IgnoreGameObjectHierarchy( _deathCorpse.GameObject )
								.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" ).Run();
							_camPos = !upTr.StartedSolid ? upTr.EndPosition : (torsoPos + Vector3.Up * 4f);
						}
					}
					else
					{
						_camPos = wallTr.Hit ? wallTr.EndPosition : eyesTx.Position;
					}
					_deathEyeBlend = ZMath.LerpFT( 0.08f, _deathEyeBlend, 1f, dt );
					_camRot = Rotation.Slerp( _deathInitialRot, eyesTx.Rotation, Math.Clamp( _deathEyeBlend, 0f, 1f ) );
					_hasCamState = true;
					cam.ZNear = 1.0f;
				}
				else
				{
					LocalFirstPersonDeathCorpse = null;
					var orbitRot = _angles.ToRotation();
					var desired = neckPos - orbitRot.Forward * 60f + orbitRot.Right * 15f;
					var tr = Scene.Trace.Ray( neckPos, desired )
						.Radius( 4f )
						.IgnoreGameObjectHierarchy( _deathCorpse.GameObject )
						.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" ).Run();
					// .Radius(4f) already keeps 4u wall clearance; cap extra pull-back so tight corners never overshoot past neckPos
					float extraPull = tr.Hit ? MathF.Min( tr.Distance * 0.25f, 1.5f ) : 0f;
					var goalPos = tr.Hit ? tr.EndPosition + (neckPos - desired).Normal * extraPull : desired;
					_camPos = _hasCamState ? Vector3.Lerp( _camPos, goalPos, Math.Clamp( dt * 14f, 0f, 1f ) ) : goalPos;
					_camRot = orbitRot;
					_hasCamState = true;
					cam.ZNear = 2f;
				}

				WorldPosition = _camPos;
				cam.WorldPosition = _camPos;
				cam.WorldRotation = _camRot;
				Sound.Listener = new Transform( _camPos, _camRot );
				float deathGmodFov = Math.Clamp( ZConVars.Fov + 5f, 75f, 105f );
				cam.FovAxis = CameraComponent.Axis.Vertical;
				cam.FieldOfView = ZMath.GModFovToVertical( deathGmodFov );
				cam.ZFar = 16000f;
				return;
			}
		}

		LocalFirstPersonDeathCorpse = null;
		var alive = GetAliveTargets();

		// Keep locked target stable even as other players die/spawn
		ZPlayer target = null;
		if ( Mode != ZSpectatorMode.FreeCam && alive.Count > 0 )
		{
			if ( _targetPlayer.IsValid() && alive.Contains( _targetPlayer ) )
			{
				target = _targetPlayer;
				_targetIndex = alive.IndexOf( target );
			}
			else
			{
				_targetIndex = ((_targetIndex % alive.Count) + alive.Count) % alive.Count;
				target = alive[_targetIndex];
				_targetPlayer = target;
			}
		}
		else if ( Mode != ZSpectatorMode.FreeCam && alive.Count == 0 )
		{
			// No alive players left: drop cleanly back into FreeCam so HUD matches camera state
			Mode = ZSpectatorMode.FreeCam;
			_targetPlayer = null;
			_freeVelocity = Vector3.Zero;
		}

		if ( Mode != ZSpectatorMode.FreeCam && target.IsValid() )
		{
			TargetDisplayName = target.PlayerData?.DisplayName ?? "Player";
			TargetRpName = !string.IsNullOrWhiteSpace( target.RpName ) ? target.RpName : TargetDisplayName;
			TargetName = TargetRpName;
			var eye = target.GetEyeTransform();

			Vector3 goalPos;
			Rotation goalRot;
			float zNear = 2f;

			if ( Mode == ZSpectatorMode.FirstPerson )
			{
				LocalFirstPersonTarget = target;
				bool targetFaked = target.Fake?.IsFaked == true;
				bool fakedOtrub = targetFaked && target.Organism?.Otrub == true;
				goalRot = fakedOtrub
					? target.Fake.GetEyesTransform().Rotation
					: target.SyncedEyeAngles.WithRoll( 0f ).ToRotation();
				var fpOrigin = target.GetHgEyePos( target.SyncedEyeAngles );
				var fpEnd = fpOrigin + goalRot.Forward * 1.5f;
				var fpReq = Scene.Trace.Ray( fpOrigin, fpEnd )
					.Radius( 2.0f )
					.IgnoreGameObjectHierarchy( target.GameObject )
					.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" );
				if ( targetFaked && target.Fake.RagdollObject.IsValid() )
					fpReq = fpReq.IgnoreGameObjectHierarchy( target.Fake.RagdollObject );
				var fpTr = fpReq.Run();
				goalPos = fpTr.Hit ? fpTr.EndPosition : fpEnd;
				zNear = 1.0f;
			}
			else
			{
				LocalFirstPersonTarget = null;
				goalRot = _angles.ToRotation();
				var dir = goalRot.Forward;
				var anchor = eye.Position + Vector3.Up * 4f;
				var desired = anchor - dir * _chaseDistance;
				var trReq = Scene.Trace.Ray( anchor, desired )
					.Radius( 4f )
					.IgnoreGameObjectHierarchy( target.GameObject )
					.WithoutTags( "player", "ragdoll", "weapon", "localweapon", "effect", "trigger", "pickup" );
				if ( target.Fake?.IsFaked == true && target.Fake.RagdollObject.IsValid() )
					trReq = trReq.IgnoreGameObjectHierarchy( target.Fake.RagdollObject );
				var tr = trReq.Run();
				float extraPull = tr.Hit ? MathF.Min( tr.Distance * 0.25f, 1.5f ) : 0f;
				goalPos = tr.Hit ? tr.EndPosition + dir * extraPull : desired;
			}

			if ( !_hasCamState || Mode == ZSpectatorMode.FirstPerson )
			{
				// Lock position tightly in FirstPerson so sprinting targets never cause camera lag into the head
				_camPos = goalPos;
				_camRot = _hasCamState && Mode == ZSpectatorMode.FirstPerson
					? Rotation.Slerp( _camRot, goalRot, Math.Clamp( dt * 28f, 0f, 1f ) )
					: goalRot;
				_hasCamState = true;
			}
			else
			{
				float lerpT = Math.Clamp( dt * 14f, 0f, 1f );
				_camPos = Vector3.Lerp( _camPos, goalPos, lerpT );
				_camRot = Rotation.Slerp( _camRot, goalRot, lerpT );
			}

			WorldPosition = _camPos;
			cam.WorldPosition = _camPos;
			cam.WorldRotation = _camRot;
			cam.ZNear = zNear;
		}
		else
		{
			LocalFirstPersonTarget = null;
			TargetName = "";
			TargetDisplayName = "";
			TargetRpName = "";
			var rot = _angles.ToRotation();
			Vector3 wish = Vector3.Zero;
			float spd = 320f;
			if ( !ZPlayer.AnyMenuOpen && !ZPlayer.RoundEndMenuOpen )
			{
				var move = Input.AnalogMove;
				spd = Input.Down( "Run" ) ? 680f : Input.Down( "Walk" ) ? 120f : 320f;
				wish = rot.Forward * move.x + rot.Left * move.y;
				if ( Input.Down( "Jump" ) ) wish += Vector3.Up;
				if ( Input.Down( "Duck" ) ) wish += Vector3.Down;
				if ( wish.LengthSquared > 1f ) wish = wish.Normal;
			}

			_freeVelocity = Vector3.Lerp( _freeVelocity, wish * spd, Math.Clamp( dt * 12f, 0f, 1f ) );
			if ( _freeVelocity.LengthSquared < 0.25f && wish.LengthSquared < 0.01f ) _freeVelocity = Vector3.Zero;

			WorldPosition += _freeVelocity * dt;
			_camPos = WorldPosition;
			_camRot = rot;
			_hasCamState = true;

			cam.WorldPosition = _camPos;
			cam.WorldRotation = _camRot;
			cam.ZNear = 2f;
		}

		// Match ZPlayer.Camera vertical Hor+ FOV convention cleanly (no vertical fish-eye!)
		Sound.Listener = new Transform( cam.WorldPosition, cam.WorldRotation );
		float baseGmodFov = Math.Clamp( ZConVars.Fov + 5f, 75f, 105f );
		cam.FovAxis = CameraComponent.Axis.Vertical;
		cam.FieldOfView = ZMath.GModFovToVertical( baseGmodFov );
		cam.ZFar = 16000f;
	}

	private static bool TryGetCorpseEyesTransform( ZCorpse corpse, out Transform eyesTx )
	{
		var smr = corpse.Renderer;
		if ( smr.IsValid() )
		{
			string headName = corpse.IsValveModel ? "ValveBiped.Bip01_Head1" : "head";
			var hbo = ZBoneUtil.GetBoneObject( smr, headName )
				?? ZBoneUtil.GetBoneObject( smr, "ValveBiped.Bip01_Head1" )
				?? ZBoneUtil.GetBoneObject( smr, "head" );
			if ( hbo.IsValid() && ZFakeRagdoll.IsFinite( hbo.WorldPosition ) && ZFakeRagdoll.IsFinite( hbo.WorldRotation ) )
			{
				var headWorld = hbo.WorldTransform.WithScale( 1f );
				var faceRot = corpse.IsValveModel
					? Rotation.LookAt( headWorld.Rotation.Right, headWorld.Rotation.Forward )
					: Rotation.LookAt( headWorld.Rotation.Forward, headWorld.Rotation.Up );
				var mdl = smr.Model;
				if ( mdl is not null && !mdl.IsError )
				{
					var bone = ZBoneUtil.GetBone( mdl, headName )
						?? ZBoneUtil.GetBone( mdl, "ValveBiped.Bip01_Head1" )
						?? ZBoneUtil.GetBone( mdl, "head" );
					var eyesAtt = mdl.GetAttachment( "eyes" );
					if ( bone is not null && eyesAtt.HasValue )
					{
						var headToEyes = bone.LocalTransform.WithScale( 1f ).ToLocal( eyesAtt.Value.WithScale( 1f ) );
						if ( ZFakeRagdoll.IsFinite( headToEyes.Position ) && headToEyes.Position.Length <= 12f )
						{
							var cand = headWorld.ToWorld( headToEyes );
							if ( ZFakeRagdoll.IsFinite( cand.Position ) && ZFakeRagdoll.IsFinite( cand.Rotation ) )
							{
								var rot = Vector3.Dot( cand.Rotation.Forward, faceRot.Forward ) > 0.7f ? cand.Rotation : faceRot;
								eyesTx = new Transform( cand.Position, rot );
								return true;
							}
						}
					}
				}

				// ValveBiped Head1 fallback: Forward=up, Right=forward toward face (matches ZFakeRagdoll:368)
				if ( corpse.IsValveModel )
				{
					eyesTx = new Transform(
						headWorld.Position + headWorld.Rotation.Forward * 3.5f + headWorld.Rotation.Right * 3.2f,
						faceRot );
				}
				else
				{
					eyesTx = new Transform(
						headWorld.Position + headWorld.Rotation.Forward * 3.5f + headWorld.Rotation.Up * 3.2f,
						faceRot );
				}
				return true;
			}
		}

		var neck = corpse.GetNeckTransform().WithScale( 1f );
		eyesTx = new Transform( neck.Position + Vector3.Up * 4f, neck.Rotation );
		return true;
	}
}
