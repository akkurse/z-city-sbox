namespace ZCity;

public sealed class ZKeybindSaveData
{
	public int Version { get; set; } = 1;
	public Dictionary<string, string> Overrides { get; set; } = new( StringComparer.OrdinalIgnoreCase );
}

public sealed record ZBindDef(
	string Id,
	string EngineAction,
	string Category,
	string TitleEn,
	string TitleRu,
	string DescEn,
	string DescRu,
	string DefaultKey,
	bool EngineManaged = false,
	bool AdminOnly = false,
	bool OtrubOnly = false
);

/// <summary>
/// Unified client-side keybind manager supporting overrides persisted to FileSystem.Data (zcity/keybinds.json),
/// combo bindings (e.g. alt+g), conflict detection, quick presets, console commands (zbind/zunbind/zbinds),
/// and seamless fallback to ProjectSettings/Input.config engine bindings.
/// Core movement/voice actions are marked EngineManaged and edited via Game.Overlay.ShowBinds().
/// </summary>
public static class ZKeybinds
{
	private const string SaveFile = "zcity/keybinds.json";
	private const string UnboundToken = "none";

	private static readonly string[] FunctionKeys =
	[
		"f1", "f2", "f3", "f4", "f5", "f6", "f7", "f8", "f9", "f10", "f11", "f12"
	];

	private static bool _loaded;
	private static ZKeybindSaveData _data = new();
	private static readonly Dictionary<string, string[]> _splitCache = new( StringComparer.OrdinalIgnoreCase );

	private static string _pendingCaptureAction = "";
	private static string _capturingAction = "";
	private static float _captureGraceUntil = -10f;

	public static int Revision { get; private set; }
	public static string CapturingActionId => !string.IsNullOrEmpty( _capturingAction ) ? _capturingAction : _pendingCaptureAction;
	public static bool IsCapturing => !string.IsNullOrEmpty( _capturingAction ) || !string.IsNullOrEmpty( _pendingCaptureAction );
	public static bool SuppressHotkeysNow => IsCapturing || Time.Now < _captureGraceUntil;

	public static readonly ZBindDef[] Catalog =
	[
		// ---- Menus ----
		new( "RadialMenu", "RadialMenu", "Menus", "Q-Menu (Radial Wheel)", "Q-Меню (Радиальное)", "Hold to open classic Z-City pie wheel (actions, weapon, gestures, supplies).", "Удерживайте для открытия кругового меню Z-City (действия, оружие, жесты).", "q" ),
		new( "Inventory", "Inventory", "Menus", "Inventory & Loot", "Инвентарь и лут", "Open armor, items, ammo dropper, and body/container looting.", "Открыть броню, предметы, сброс патронов и лут.", "i" ),
		new( "GameMenu", "GameMenu", "Menus", "Z-City Menu", "Меню Z-City", "Open Appearance, Binds, Settings, Guide, Shop and Admin tools.", "Открыть внешность, бинды, настройки, гайд и админку.", "m" ),
		new( "BuyMenu", "BuyMenu", "Menus", "Buy Menu (Backup)", "Меню закупки (резерв)", "Backup key to open TDM / Counter-Strike Buy Menu in Buy Zone.", "Запасная клавиша меню закупки TDM / CS в зоне закупки.", "o" ),
		new( "Score", "Score", "Menus", "Scoreboard", "Таблица игроков", "Hold to view players, pings, mute toggles and match info.", "Удерживайте для просмотра игроков, пинга и мутов.", "tab" ),
		new( "Chat", "Chat", "Menus", "Open Chat", "Открыть чат", "Open proximity/team/radio/system chat input.", "Открыть ввод чата (обычный, командный, рация).", "enter" ),
		new( "TraitorPanel", "TraitorPanel", "Menus", "Traitor Briefing", "Панель предателя", "Toggle traitor objectives & ally roster (Homicide Traitor).", "Показать цели и союзников предателя.", "f4" ),

		// ---- Movement ----
		new( "LeanLeft", "LeanLeft", "Movement", "Lean Left", "Наклон влево", "Tilt upper body left to peek around cover.", "Наклон корпуса влево из-за укрытия.", "z" ),
		new( "LeanRight", "LeanRight", "Movement", "Lean Right", "Наклон вправо", "Tilt upper body right to peek around cover.", "Наклон корпуса вправо из-за укрытия.", "c" ),
		new( "Fake", "Fake", "Movement", "Fake Ragdoll", "Рэгдолл (Fake)", "Collapse into conscious ragdoll or stand back up.", "Упасть в управляемый рэгдолл или встать.", "h" ),
		new( "AltLook", "AltLook", "Movement", "Free Look", "Свободный взгляд", "Hold to rotate head without turning your body/gun.", "Удерживайте, чтобы осмотреться головой.", "mouse3" ),
		new( "Zoom", "Zoom", "Movement", "Focus Zoom", "Зум взгляда", "Hold to squint / focus forward camera view.", "Удерживайте для фокусировки взгляда.", "u" ),
		new( "HoldBreath", "HoldBreath", "Movement", "Hold Breath", "Задержка дыхания", "Standalone hold-breath key (gas, water, steady aim).", "Отдельная клавиша задержки дыхания (газ, вода, прицел).", "" ),

		// ---- Combat ----
		new( "Drop", "Drop", "Combat", "Drop Weapon", "Выбросить оружие", "Drop currently held weapon/item.", "Выбросить текущий предмет в руках.", "g" ),
		new( "Reload", "Reload", "Combat", "Reload / Med Mode", "Перезарядка / Режим", "Reload firearm or cycle medkit / bloodbag mode.", "Перезарядить оружие или сменить режим медицины.", "r" ),
		new( "CheckMag", "CheckMag", "Combat", "Check Magazine", "Проверить магазин", "Inspect approximate round count in current magazine.", "Посмотреть остаток патронов в магазине.", "t" ),
		new( "FireMode", "FireMode", "Combat", "Fire Mode / Buy Zone", "Режим огня / Закупка", "Cycle fire mode / safety (opens Buy Menu in TDM/CS Buy Zone).", "Сменить режим огня (в зоне закупки TDM/CS открывает Buy Menu).", "b" ),
		new( "Posture", "Posture", "Combat", "Cycle Posture", "Сменить стойку", "Cycle weapon hold posture (hipfire, low/high ready, cover, etc.).", "Переключить стойку удержания оружия.", "k" ),
		new( "Inspect", "Inspect", "Combat", "Inspect Weapon", "Осмотр оружия", "Play weapon inspection animation.", "Осмотреть текущее оружие.", "y" ),
		new( "Bipod", "Bipod", "Combat", "Bipod / Rest", "Сошки / упор", "Rest weapon on surface or deploy/pickup bipod.", "Упереть оружие или поставить/убрать сошки.", "j" ),
		new( "View", "View", "Combat", "Leg Kick / Spec Cam", "Удар ногой / Камера", "Quick leg kick / breach door while alive, or cycle spectator cam.", "Удар ногой / выбить дверь, или камера в наблюдении.", "x" ),
		new( "Flashlight", "Flashlight", "Combat", "Flashlight / Forgive TK", "Фонарик / Простить TK", "Toggle flashlight or forgive a recent teamkill prompt.", "Вкл/выкл фонарик или простить тимкилл.", "f" ),
		new( "Radio", "Radio", "Combat", "NVG / Walkie-Talkie", "ПНВ / Рация", "Toggle worn night-vision goggles or equipped radio.", "Вкл/выкл ПНВ или рацию.", "n" ),

		// ---- Quick Actions ----
		new( "UnloadAmmo", null, "Quick Actions", "Unload Magazine", "Разрядить оружие", "Quickly unload ammo from the active firearm into reserve.", "Быстро разрядить патроны из текущего оружия в запас.", "" ),
		new( "ResetPosture", null, "Quick Actions", "Reset Posture", "Сбросить стойку", "Instantly return weapon posture to Regular Hold.", "Мгновенно вернуть стандартную стойку оружия.", "" ),
		new( "ToggleLaser", null, "Quick Actions", "Toggle Laser / Light", "Лазер / ЛЦУ", "Cycle mounted underbarrel laser/light modes.", "Переключить режим установленного ЛЦУ / фонаря.", "" ),
		new( "RollDrum", null, "Quick Actions", "Spin Revolver Cylinder", "Крутить барабан", "Spin cylinder on revolvers (Russian Roulette).", "Прокрутить барабан револьвера (русская рулетка).", "" ),
		new( "PlayPhrase", null, "Quick Actions", "Say Phrase", "Сказать фразу", "Speak a random character voice line / phrase.", "Произнести случайную фразу персонажа.", "" ),
		new( "RandomGesture", null, "Quick Actions", "Random Gesture", "Случайный жест", "Perform a random hand/body gesture.", "Показать случайный жест рукой.", "" ),
		new( "Surrender", null, "Quick Actions", "Surrender", "Сдаться", "Drop held weapon and raise hands in surrender.", "Бросить оружие и поднять руки.", "" ),
		new( "CheckVitals", null, "Quick Actions", "Check Self Vitals", "Осмотреть себя", "Run a quick self-check report into system chat.", "Вывести краткий самоосмотр в системный чат.", "" ),
		new( "Suicide", null, "Quick Actions", "Toggle Suicide Aim", "Суицид", "Raise or lower suicide-capable weapon.", "Поднять или опустить оружие к голове.", "" ),
		new( "GiveUp", null, "Quick Actions", "Give Up (Otrub)", "Сдаться (в отрубе)", "Hold while unconscious to end life immediately.", "Удерживайте без сознания, чтобы сдаться.", "k", OtrubOnly: true ),

		// ---- Admin ----
		new( "Noclip", "Noclip", "Admin", "Admin Noclip", "Полёт админа", "Toggle admin noclip flight (F2 also works when default).", "Полёт сквозь стены для админов (по умолчанию также F2).", "p", AdminOnly: true ),

		// ---- Core / Engine-managed (edited in Game.Overlay.ShowBinds) ----
		new( "Forward", "Forward", "Engine", "Move Forward", "Движение вперёд", "Core movement (configure in s&box Native Binds).", "Базовое движение (настройка в s&box Binds).", "w", EngineManaged: true ),
		new( "Backward", "Backward", "Engine", "Move Backward", "Движение назад", "Core movement (configure in s&box Native Binds).", "Базовое движение (настройка в s&box Binds).", "s", EngineManaged: true ),
		new( "Left", "Left", "Engine", "Move Left", "Шаг влево", "Core movement (configure in s&box Native Binds).", "Базовое движение (настройка в s&box Binds).", "a", EngineManaged: true ),
		new( "Right", "Right", "Engine", "Move Right", "Шаг вправо", "Core movement (configure in s&box Native Binds).", "Базовое движение (настройка в s&box Binds).", "d", EngineManaged: true ),
		new( "Jump", "Jump", "Engine", "Jump", "Прыжок", "Core movement (configure in s&box Native Binds).", "Базовое движение (настройка в s&box Binds).", "space", EngineManaged: true ),
		new( "Run", "Run", "Engine", "Sprint / Hold Breath", "Бег / Задержка дыхания", "Core movement (configure in s&box Native Binds).", "Базовое движение (настройка в s&box Binds).", "shift", EngineManaged: true ),
		new( "Duck", "Duck", "Engine", "Crouch", "Присед", "Core movement (configure in s&box Native Binds).", "Базовое движение (настройка в s&box Binds).", "ctrl", EngineManaged: true ),
		new( "Walk", "Walk", "Engine", "Slow Walk / Whisper", "Медленный шаг / Шёпот", "Core modifier (configure in s&box Native Binds).", "Модификатор шага и шёпота (s&box Binds).", "alt", EngineManaged: true ),
		new( "Use", "Use", "Engine", "Interact / Pickup / Loot", "Действие / Подобрать", "Core interaction (configure in s&box Native Binds).", "Базовое взаимодействие (s&box Binds).", "e", EngineManaged: true ),
		new( "attack1", "attack1", "Engine", "Fire / Primary", "Огонь / ЛКМ", "Core combat (configure in s&box Native Binds).", "Базовая атака (s&box Binds).", "mouse1", EngineManaged: true ),
		new( "attack2", "attack2", "Engine", "Aim / Secondary", "Прицел / ПКМ", "Core combat (configure in s&box Native Binds).", "Базовый прицел (s&box Binds).", "mouse2", EngineManaged: true ),
		new( "Voice", "Voice", "Engine", "Proximity Voice", "Голосовой чат", "Push-to-talk (configure in s&box Native Binds).", "Рация / голос (s&box Binds).", "v", EngineManaged: true ),
		new( "Slot1", "Slot1", "Engine", "Slot 1 (Hands / Melee)", "Слот 1 (Руки / Ближний)", "Weapon slot (configure in s&box Native Binds).", "Слот оружия (s&box Binds).", "1", EngineManaged: true ),
		new( "Slot2", "Slot2", "Engine", "Slot 2 (Primary)", "Слот 2 (Основное)", "Weapon slot (configure in s&box Native Binds).", "Слот оружия (s&box Binds).", "2", EngineManaged: true ),
		new( "Slot3", "Slot3", "Engine", "Slot 3 (Secondary)", "Слот 3 (Вторичное)", "Weapon slot (configure in s&box Native Binds).", "Слот оружия (s&box Binds).", "3", EngineManaged: true ),
		new( "Slot4", "Slot4", "Engine", "Slot 4 (Medicine)", "Слот 4 (Медицина)", "Weapon slot (configure in s&box Native Binds).", "Слот оружия (s&box Binds).", "4", EngineManaged: true ),
		new( "Slot5", "Slot5", "Engine", "Slot 5 (Explosives)", "Слот 5 (Взрывчатка)", "Weapon slot (configure in s&box Native Binds).", "Слот оружия (s&box Binds).", "5", EngineManaged: true ),
		new( "Slot6", "Slot6", "Engine", "Slot 6", "Слот 6", "Weapon slot (configure in s&box Native Binds).", "Слот оружия (s&box Binds).", "6", EngineManaged: true ),
		new( "SlotPrev", "SlotPrev", "Engine", "Previous Item", "Пред. предмет", "Scroll up (configure in s&box Native Binds).", "Колесо вверх (s&box Binds).", "mwheelup", EngineManaged: true ),
		new( "SlotNext", "SlotNext", "Engine", "Next Item", "След. предмет", "Scroll down (configure in s&box Native Binds).", "Колесо вниз (s&box Binds).", "mwheeldown", EngineManaged: true )
	];

	private static readonly Dictionary<string, ZBindDef> ById = Catalog.ToDictionary( d => d.Id, StringComparer.OrdinalIgnoreCase );

	private static void EnsureLoaded()
	{
		if ( _loaded ) return;
		_loaded = true;
		if ( Application.IsDedicatedServer ) return;
		try
		{
			if ( FileSystem.Data.FileExists( SaveFile ) )
			{
				var loaded = FileSystem.Data.ReadJson<ZKeybindSaveData>( SaveFile );
				if ( loaded is not null )
				{
					_data = loaded;
					_data.Overrides ??= new( StringComparer.OrdinalIgnoreCase );
				}
			}
		}
		catch { }
	}

	private static void Save()
	{
		if ( Application.IsDedicatedServer ) return;
		try
		{
			FileSystem.Data.CreateDirectory( "zcity" );
			FileSystem.Data.WriteJson( SaveFile, _data );
		}
		catch { }
	}

	private static void Bump()
	{
		_splitCache.Clear();
		Revision++;
	}

	public static ZBindDef GetDef( string actionId )
		=> !string.IsNullOrEmpty( actionId ) && ById.TryGetValue( actionId, out var d ) ? d : null;

	public static bool HasOverride( string actionId )
	{
		EnsureLoaded();
		return !string.IsNullOrEmpty( actionId ) && _data.Overrides.ContainsKey( actionId );
	}

	private static string NormalizeToken( string token )
	{
		if ( string.IsNullOrWhiteSpace( token ) ) return "";
		string t = token.Trim().ToLowerInvariant();
		return t switch
		{
			"lmb" or "mouse_left" or "leftmouse" => "mouse1",
			"rmb" or "mouse_right" or "rightmouse" => "mouse2",
			"mmb" or "mouse_middle" or "middlemouse" => "mouse3",
			"m4" or "mouse_4" => "mouse4",
			"m5" or "mouse_5" => "mouse5",
			"lshift" or "rshift" => "shift",
			"lctrl" or "rctrl" or "control" or "lcontrol" or "rcontrol" => "ctrl",
			"lalt" or "ralt" => "alt",
			"esc" => "escape",
			"return" => "enter",
			"unbound" or "clear" or "-" => UnboundToken,
			_ => t
		};
	}

	private static string NormalizeCombo( string combo )
	{
		if ( string.IsNullOrWhiteSpace( combo ) ) return UnboundToken;
		string raw = combo.Trim().ToLowerInvariant();
		if ( raw == UnboundToken || raw == "unbound" || raw == "clear" ) return UnboundToken;
		var parts = raw.Split( '+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
		var seen = new List<string>( 3 );
		foreach ( var p in parts )
		{
			string n = NormalizeToken( p );
			if ( string.IsNullOrEmpty( n ) || n == UnboundToken || n == "escape" ) continue;
			if ( !seen.Contains( n, StringComparer.OrdinalIgnoreCase ) )
				seen.Add( n );
			if ( seen.Count >= 3 ) break;
		}
		return seen.Count == 0 ? UnboundToken : string.Join( "+", seen );
	}

	private static string[] GetSplitKeys( string normalized )
	{
		if ( string.IsNullOrEmpty( normalized ) || normalized == UnboundToken ) return Array.Empty<string>();
		if ( _splitCache.TryGetValue( normalized, out var cached ) ) return cached;
		var parts = normalized.Split( '+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
		_splitCache[normalized] = parts;
		return parts;
	}

	private static bool EvalComboDown( string[] keys )
	{
		if ( keys.Length == 0 ) return false;
		for ( int i = 0; i < keys.Length; i++ )
		{
			if ( !Input.Keyboard.Down( keys[i] ) ) return false;
		}
		return true;
	}

	private static bool EvalComboPressed( string[] keys )
	{
		if ( keys.Length == 0 ) return false;
		if ( keys.Length == 1 ) return Input.Keyboard.Pressed( keys[0] );
		bool anyPressed = false;
		for ( int i = 0; i < keys.Length; i++ )
		{
			if ( !Input.Keyboard.Down( keys[i] ) ) return false;
			if ( Input.Keyboard.Pressed( keys[i] ) ) anyPressed = true;
		}
		return anyPressed;
	}

	private static bool EvalComboReleased( string[] keys )
	{
		if ( keys.Length == 0 ) return false;
		if ( keys.Length == 1 ) return Input.Keyboard.Released( keys[0] );
		bool anyReleased = false;
		for ( int i = 0; i < keys.Length; i++ )
		{
			bool rel = Input.Keyboard.Released( keys[i] );
			if ( rel ) anyReleased = true;
			else if ( !Input.Keyboard.Down( keys[i] ) ) return false;
		}
		return anyReleased;
	}

	public static bool Down( string actionId )
	{
		if ( SuppressHotkeysNow ) return false;
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null ) return Input.Down( actionId );

		if ( !def.EngineManaged && _data.Overrides.TryGetValue( def.Id, out var ov ) )
		{
			if ( string.IsNullOrEmpty( ov ) || ov == UnboundToken ) return false;
			return EvalComboDown( GetSplitKeys( ov ) );
		}
		if ( !string.IsNullOrEmpty( def.EngineAction ) )
			return Input.Down( def.EngineAction );
		if ( !string.IsNullOrEmpty( def.DefaultKey ) )
			return EvalComboDown( GetSplitKeys( def.DefaultKey ) );
		return false;
	}

	public static bool Pressed( string actionId )
	{
		if ( SuppressHotkeysNow ) return false;
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null ) return Input.Pressed( actionId );

		if ( !def.EngineManaged && _data.Overrides.TryGetValue( def.Id, out var ov ) )
		{
			if ( string.IsNullOrEmpty( ov ) || ov == UnboundToken ) return false;
			return EvalComboPressed( GetSplitKeys( ov ) );
		}
		if ( !string.IsNullOrEmpty( def.EngineAction ) )
			return Input.Pressed( def.EngineAction );
		if ( !string.IsNullOrEmpty( def.DefaultKey ) )
			return EvalComboPressed( GetSplitKeys( def.DefaultKey ) );
		return false;
	}

	public static bool Released( string actionId )
	{
		if ( SuppressHotkeysNow ) return false;
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null ) return Input.Released( actionId );

		if ( !def.EngineManaged && _data.Overrides.TryGetValue( def.Id, out var ov ) )
		{
			if ( string.IsNullOrEmpty( ov ) || ov == UnboundToken ) return false;
			return EvalComboReleased( GetSplitKeys( ov ) );
		}
		if ( !string.IsNullOrEmpty( def.EngineAction ) )
			return Input.Released( def.EngineAction );
		if ( !string.IsNullOrEmpty( def.DefaultKey ) )
			return EvalComboReleased( GetSplitKeys( def.DefaultKey ) );
		return false;
	}

	public static void SetOverride( string actionId, string combo )
	{
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null || def.EngineManaged ) return;
		string norm = NormalizeCombo( combo );
		string defNorm = string.IsNullOrEmpty( def.DefaultKey ) ? UnboundToken : NormalizeCombo( def.DefaultKey );
		if ( string.Equals( norm, defNorm, StringComparison.OrdinalIgnoreCase ) )
			_data.Overrides.Remove( def.Id );
		else
			_data.Overrides[def.Id] = norm;
		Bump();
		Save();
	}

	public static void Unbind( string actionId )
	{
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null || def.EngineManaged ) return;
		_data.Overrides[def.Id] = UnboundToken;
		Bump();
		Save();
	}

	public static void ResetBind( string actionId )
	{
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null || def.EngineManaged ) return;
		if ( _data.Overrides.Remove( def.Id ) )
		{
			Bump();
			Save();
		}
	}

	public static void ResetAll()
	{
		EnsureLoaded();
		CancelCapture();
		_data.Overrides.Clear();
		Bump();
		Save();
	}

	/// <summary>Quick ergonomic preset: Q = Q-Menu, Mouse4/Mouse5 = Lean Left / Lean Right.</summary>
	public static void ApplySideMouseLeanPreset()
	{
		EnsureLoaded();
		CancelCapture();
		_data.Overrides.Remove( "RadialMenu" );
		_data.Overrides["LeanLeft"] = "mouse4";
		_data.Overrides["LeanRight"] = "mouse5";
		Bump();
		Save();
	}

	public static void BeginCapture( string actionId )
	{
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null || def.EngineManaged ) return;
		if ( !string.IsNullOrEmpty( _capturingAction ) )
		{
			_capturingAction = "";
			Input.Keyboard.CancelCapture();
		}
		_pendingCaptureAction = def.Id;
		Revision++;
	}

	public static void CancelCapture()
	{
		bool hadAny = IsCapturing;
		_pendingCaptureAction = "";
		if ( !string.IsNullOrEmpty( _capturingAction ) )
		{
			_capturingAction = "";
			Input.Keyboard.CancelCapture();
		}
		if ( hadAny )
		{
			_captureGraceUntil = Time.Now + 0.18f;
			Revision++;
		}
	}

	public static void TickCapture()
	{
		if ( Application.IsDedicatedServer ) return;

		// Wait until the UI mouse click releasing the bind button finishes before starting capture
		if ( !string.IsNullOrEmpty( _pendingCaptureAction ) && !Input.Keyboard.Down( "mouse1" ) )
		{
			_capturingAction = _pendingCaptureAction;
			_pendingCaptureAction = "";
			Input.Keyboard.Capture( OnCapturedButtons );
			Revision++;
			return;
		}

		if ( string.IsNullOrEmpty( _capturingAction ) ) return;

		if ( Input.EscapePressed )
		{
			CancelCapture();
			return;
		}

		// Input.Keyboard.Capture intentionally ignores function keys (F1-F12), so poll them manually
		for ( int i = 0; i < FunctionKeys.Length; i++ )
		{
			string fk = FunctionKeys[i];
			if ( Input.Keyboard.Pressed( fk ) )
			{
				string target = _capturingAction;
				_capturingAction = "";
				Input.Keyboard.CancelCapture();
				_captureGraceUntil = Time.Now + 0.18f;
				SetOverride( target, fk );
				ZMath.PlayMountedUi( "mount://gmod/sound/shitty/tap_depress.wav.vsnd", 0.50f, 1.08f, ZSounds.UiPress );
				return;
			}
		}
	}

	private static void OnCapturedButtons( IReadOnlyList<string> buttons )
	{
		if ( string.IsNullOrEmpty( _capturingAction ) ) return;
		string target = _capturingAction;
		_capturingAction = "";
		_captureGraceUntil = Time.Now + 0.18f;

		if ( buttons is null || buttons.Count == 0 )
		{
			Revision++;
			return;
		}

		var cleaned = new List<string>( 3 );
		for ( int i = 0; i < buttons.Count; i++ )
		{
			string n = NormalizeToken( buttons[i] );
			if ( string.IsNullOrEmpty( n ) || n == UnboundToken || n == "escape" ) continue;
			if ( !cleaned.Contains( n, StringComparer.OrdinalIgnoreCase ) )
				cleaned.Add( n );
			if ( cleaned.Count >= 3 ) break;
		}
		if ( cleaned.Count == 0 )
		{
			Revision++;
			return;
		}

		SetOverride( target, string.Join( "+", cleaned ) );
		ZMath.PlayMountedUi( "mount://gmod/sound/shitty/tap_depress.wav.vsnd", 0.50f, 1.08f, ZSounds.UiPress );
	}

	public static string GetRawBind( string actionId )
	{
		EnsureLoaded();
		var def = GetDef( actionId );
		if ( def is null )
		{
			string orig = Input.GetButtonOrigin( actionId );
			return string.IsNullOrWhiteSpace( orig ) ? "" : NormalizeCombo( orig );
		}

		if ( !def.EngineManaged && _data.Overrides.TryGetValue( def.Id, out var ov ) )
			return (string.IsNullOrEmpty( ov ) || ov == UnboundToken) ? "" : ov;

		if ( !string.IsNullOrEmpty( def.EngineAction ) )
		{
			string orig = Input.GetButtonOrigin( def.EngineAction );
			if ( !string.IsNullOrWhiteSpace( orig ) && !string.Equals( orig, "None", StringComparison.OrdinalIgnoreCase ) )
			{
				string norm = NormalizeCombo( orig );
				return norm == UnboundToken ? "" : norm;
			}
		}

		return string.IsNullOrEmpty( def.DefaultKey ) ? "" : NormalizeCombo( def.DefaultKey );
	}

	private static string FormatSingleToken( string token ) => token.ToLowerInvariant() switch
	{
		"mouse1" => "LMB",
		"mouse2" => "RMB",
		"mouse3" => "MMB",
		"mouse4" => "MOUSE4",
		"mouse5" => "MOUSE5",
		"mwheelup" => "MWHEEL↑",
		"mwheeldown" => "MWHEEL↓",
		"shift" => "SHIFT",
		"ctrl" => "CTRL",
		"alt" => "ALT",
		"space" => "SPACE",
		"enter" => "ENTER",
		"tab" => "TAB",
		"backspace" => "BKSP",
		_ => token.ToUpperInvariant()
	};

	public static string GetKeyLabel( string actionId )
	{
		string raw = GetRawBind( actionId );
		if ( string.IsNullOrEmpty( raw ) || raw == UnboundToken ) return "—";
		var parts = GetSplitKeys( raw );
		if ( parts.Length == 0 ) return "—";
		if ( parts.Length == 1 ) return FormatSingleToken( parts[0] );
		var formatted = new string[parts.Length];
		for ( int i = 0; i < parts.Length; i++ )
			formatted[i] = FormatSingleToken( parts[i] );
		return string.Join( "+", formatted );
	}

	public static string GetCanonicalComboForComparison( string actionId )
	{
		string raw = GetRawBind( actionId );
		if ( string.IsNullOrEmpty( raw ) || raw == UnboundToken ) return "";
		var parts = GetSplitKeys( raw );
		if ( parts.Length == 0 ) return "";
		if ( parts.Length == 1 ) return parts[0].ToLowerInvariant();
		return string.Join( "+", parts.OrderBy( p => p, StringComparer.OrdinalIgnoreCase ).Select( p => p.ToLowerInvariant() ) );
	}

	public static List<string> GetConflicts( string actionId, bool ru )
	{
		var res = new List<string>();
		var self = GetDef( actionId );
		if ( self is null || self.OtrubOnly ) return res;
		string myCombo = GetCanonicalComboForComparison( self.Id );
		if ( string.IsNullOrEmpty( myCombo ) ) return res;

		for ( int i = 0; i < Catalog.Length; i++ )
		{
			var other = Catalog[i];
			if ( other.OtrubOnly || string.Equals( other.Id, self.Id, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( other.AdminOnly && !ZGameManager.IsAdminUiAllowed() ) continue;
			string otherCombo = GetCanonicalComboForComparison( other.Id );
			if ( string.Equals( myCombo, otherCombo, StringComparison.OrdinalIgnoreCase ) )
				res.Add( ru ? other.TitleRu : other.TitleEn );
		}
		return res;
	}

	[ConCmd( "zbind" )]
	public static void CmdZBind( string key = "", string action = "" )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( string.IsNullOrWhiteSpace( key ) || string.IsNullOrWhiteSpace( action ) )
		{
			ZNotify.PushSystemChatLocal( "Usage: zbind <key> <action>  (e.g. zbind q RadialMenu, zbind mouse4 LeanLeft). Type zbinds to list actions.", ZNotifyTone.Info );
			return;
		}
		var def = Catalog.FirstOrDefault( d =>
			string.Equals( d.Id, action.Trim(), StringComparison.OrdinalIgnoreCase )
			|| string.Equals( d.TitleEn, action.Trim(), StringComparison.OrdinalIgnoreCase ) );
		if ( def is null )
		{
			ZNotify.PushSystemChatLocal( $"Unknown action '{action}'. Type zbinds to list all actions.", ZNotifyTone.Warn );
			return;
		}
		if ( def.EngineManaged )
		{
			ZNotify.PushSystemChatLocal( $"'{def.Id}' is engine-managed — opening s&box Native Binds.", ZNotifyTone.Info );
			Game.Overlay.ShowBinds();
			return;
		}
		SetOverride( def.Id, key );
		ZNotify.PushSystemChatLocal( $"Bound {def.Id} → [{GetKeyLabel( def.Id )}]", ZNotifyTone.Good );
	}

	[ConCmd( "zunbind" )]
	public static void CmdZUnbind( string action = "" )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( string.IsNullOrWhiteSpace( action ) )
		{
			ZNotify.PushSystemChatLocal( "Usage: zunbind <action> (type zbinds to list actions).", ZNotifyTone.Info );
			return;
		}
		var def = GetDef( action.Trim() );
		if ( def is null || def.EngineManaged )
		{
			ZNotify.PushSystemChatLocal( $"Cannot unbind '{action}' here (unknown or engine-managed).", ZNotifyTone.Warn );
			return;
		}
		Unbind( def.Id );
		ZNotify.PushSystemChatLocal( $"Unbound {def.Id}.", ZNotifyTone.Good );
	}

	[ConCmd( "zbinds" )]
	public static void CmdZBinds()
	{
		if ( Application.IsDedicatedServer ) return;
		Log.Info( "=== Z-City Keybinds ===" );
		foreach ( var d in Catalog )
		{
			if ( d.AdminOnly && !ZGameManager.IsAdminUiAllowed() ) continue;
			string src = d.EngineManaged ? " [s&box]" : (HasOverride( d.Id ) ? " [custom]" : "");
			Log.Info( $"  {d.Id,-16} -> {GetKeyLabel( d.Id ),-12} ({d.Category}){src} - {d.TitleEn}" );
		}
		ZNotify.PushSystemChatLocal( "Listed all Z-City binds in console. Open [M] → BINDS to rebind visually.", ZNotifyTone.Info );
	}

	[ConCmd( "zbind_reset" )]
	public static void CmdZBindReset()
	{
		if ( Application.IsDedicatedServer ) return;
		ResetAll();
		ZNotify.PushSystemChatLocal( "All Z-City keybinds reset to defaults (Q = Q-Menu, Z/C = Lean).", ZNotifyTone.Good );
	}
}
