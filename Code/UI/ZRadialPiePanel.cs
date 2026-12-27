namespace ZCity;

public sealed record ZQMenuOpt(
	string Label,
	Action OnClick,
	bool IsSubmenu = false,
	Action OnRightClick = null,
	bool StayOpenOnClick = false,
	Color? BaseColor = null,
	Color? HoverColor = null,
	string IconPath = null,
	string[] SubRings = null,
	Action<int> OnRingClick = null
);

/// <summary>
/// 1:1 circular pie-wedge radial wheel matching original GitHub Z-City (lua/homigrad/cl_hud.lua).
/// Draws borderless OutExpo-animated pie sectors clockwise from 12 o'clock with crimson hover pop-out,
/// concentric multibutton rings, optional icons, and top-left RP name / role slide-in via Sandbox.Painter.
/// </summary>
public sealed class ZRadialPiePanel : Sandbox.UI.Panel
{
	private static readonly Color ColBlack = Color.FromBytes( 0, 0, 0, 152 );
	private static readonly Color ColSubmenu = Color.FromBytes( 40, 0, 55, 152 );
	private static readonly Color ColHover = Color.FromBytes( 176, 40, 40, 125 );

	private static readonly Dictionary<string, Texture> IconCache = new( StringComparer.OrdinalIgnoreCase );

	private float[] _sliceHover = Array.Empty<float>();
	private Vector2 _lastDrawSize = new( 1920f, 1080f );
	private int _lastHoverSlice = -1;
	private int _lastHoverRing = -1;

	public List<ZQMenuOpt> Options { get; set; } = new();
	public bool IsSubmenu { get; set; }
	public bool IsPaining { get; set; }
	public string PlayerName { get; set; } = "";
	public Color PlayerColor { get; set; } = Color.White;
	public string RoleTitle { get; set; } = "";
	public Color RoleColor { get; set; } = Color.FromBytes( 128, 0, 0 );
	public float OpenAnim { get; set; }
	public float AlphaAnim { get; set; }

	public int HoverIndex { get; private set; } = -1;
	public int HoverRingIndex { get; private set; } = -1;

	public event Action<int, int, bool> SliceClicked;
	public event Action<bool> OutsideClicked;
	public event Action<int, int> HoverChanged;

	public void RequestRepaint()
	{
		Style.Dirty();
	}

	public void ResetHoverState()
	{
		HoverIndex = -1;
		HoverRingIndex = -1;
		_lastHoverSlice = -1;
		_lastHoverRing = -1;
		if ( _sliceHover.Length > 0 )
			Array.Clear( _sliceHover );
	}

	private static float EaseOutExpo( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		return x >= 0.999f ? 1f : 1f - MathF.Pow( 2f, -10f * x );
	}

	private static Texture GetIcon( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		if ( IconCache.TryGetValue( path, out var tex ) ) return tex;
		try
		{
			tex = Texture.Load( path, false );
		}
		catch
		{
			tex = null;
		}
		IconCache[path] = tex;
		return tex;
	}

	public void UpdateSelection( bool cursorMoved, float dt )
	{
		int count = Options?.Count ?? 0;
		if ( _sliceHover.Length != count )
			_sliceHover = count > 0 ? new float[count] : Array.Empty<float>();

		float w = _lastDrawSize.x > 1f ? _lastDrawSize.x : (Box.Rect.Width > 1f ? Box.Rect.Width : 1920f);
		float h = _lastDrawSize.y > 1f ? _lastDrawSize.y : (Box.Rect.Height > 1f ? Box.Rect.Height : 1080f);
		float sx = Box.Rect.Width > 1f ? w / Box.Rect.Width : 1f;
		float sy = Box.Rect.Height > 1f ? h / Box.Rect.Height : 1f;
		var localMouse = (Mouse.Position - Box.Rect.TopLeft) * new Vector2( sx, sy );
		var center = new Vector2( w * 0.5f, h * 0.5f );
		var delta = localMouse - center;
		float dist = delta.Length;

		float eased = MathF.Max( 0.05f, EaseOutExpo( OpenAnim ) );
		float baseR = h * (IsSubmenu ? 0.40f : 0.45f) * eased;

		int newSlice = -1;
		int newRing = -1;

		if ( cursorMoved && count > 0 && dist > 4f && dist <= baseR * 1.12f )
		{
			float mouseDeg = MathF.Atan2( delta.y, delta.x ) * (180f / MathF.PI);
			float relDeg = ((mouseDeg + 90f) % 360f + 360f) % 360f;
			float partDeg = 360f / count;
			newSlice = Math.Clamp( (int)(relDeg / partDeg), 0, count - 1 );

			var rings = Options[newSlice].SubRings;
			if ( rings is { Length: > 0 } )
			{
				float t = Math.Clamp( dist / MathF.Max( baseR, 1f ), 0f, 0.9999f );
				newRing = Math.Clamp( (int)(t * rings.Length), 0, rings.Length - 1 );
			}
		}

		HoverIndex = newSlice;
		HoverRingIndex = newRing;

		if ( newSlice != _lastHoverSlice || newRing != _lastHoverRing )
		{
			_lastHoverSlice = newSlice;
			_lastHoverRing = newRing;
			if ( newSlice >= 0 )
				HoverChanged?.Invoke( newSlice, newRing );
		}

		float k = Math.Clamp( dt * 14f, 0f, 1f );
		for ( int i = 0; i < count; i++ )
		{
			float target = i == HoverIndex ? 1f : 0f;
			_sliceHover[i] += (target - _sliceHover[i]) * k;
		}
	}

	protected override void OnMouseDown( MousePanelEvent e )
	{
		if ( AlphaAnim <= 0.05f ) return;
		if ( e.MouseButton == MouseButtons.Left )
		{
			if ( HoverIndex >= 0 && HoverIndex < (Options?.Count ?? 0) )
				SliceClicked?.Invoke( HoverIndex, HoverRingIndex, false );
			else
				OutsideClicked?.Invoke( false );
			e.StopPropagation();
		}
		else if ( e.MouseButton == MouseButtons.Right )
		{
			if ( HoverIndex >= 0 && HoverIndex < (Options?.Count ?? 0) )
				SliceClicked?.Invoke( HoverIndex, HoverRingIndex, true );
			else
				OutsideClicked?.Invoke( true );
			e.StopPropagation();
		}
	}

	private static void DrawTextClean( Painter painter, string text, Rect rect, float size, Color color, int weight = 800, TextFlag align = TextFlag.Center | TextFlag.WordWrap )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		painter.TextStyle = new TextStyle( "Bahnschrift", size, color )
			.WithWeight( weight )
			.WithAlignment( align );
		painter.Text( text, rect );
	}

	public override void OnDraw( Painter painter )
	{
		_lastDrawSize = painter.Bounds.Size;
		if ( AlphaAnim <= 0.01f ) return;

		float w = painter.Bounds.Width;
		float h = painter.Bounds.Height;
		if ( w < 4f || h < 4f ) return;

		painter.Opacity = Math.Clamp( AlphaAnim, 0f, 1f );
		painter.Stroke = Stroke.None;

		var center = new Vector2( w * 0.5f, h * 0.5f );
		float eased = EaseOutExpo( OpenAnim );
		float baseR = h * (IsSubmenu ? 0.40f : 0.45f) * eased;

		int count = Options?.Count ?? 0;
		if ( count > 0 && baseR > 8f )
		{
			float partDeg = 360f / count;
			float labelSize = Math.Clamp( w * (10f / 640f) * (count >= 10 ? 0.66f : 0.78f), 17f, 26f );
			float ringSize = Math.Clamp( w * (10f / 640f) * 0.65f, 13f, 20f );

			for ( int i = 0; i < count; i++ )
			{
				var opt = Options[i];
				float sel = (i < _sliceHover.Length) ? _sliceHover[i] : 0f;
				float startDeg = -90f + i * partDeg;
				float midRad = (startDeg + partDeg * 0.5f) * (MathF.PI / 180f);
				float cosM = MathF.Cos( midRad );
				float sinM = MathF.Sin( midRad );
				float wedgeR = baseR * (1f + 0.10f * sel);

				if ( opt.SubRings is { Length: > 0 } rings )
				{
					painter.Fill = opt.BaseColor ?? ColBlack;
					painter.Stroke = Stroke.None;
					painter.Pie( center, baseR, startDeg, partDeg );

					for ( int k = 0; k < rings.Length; k++ )
					{
						float r0 = baseR * (k / (float)rings.Length);
						float r1 = baseR * ((k + 1) / (float)rings.Length);
						if ( i == HoverIndex && k == HoverRingIndex )
						{
							painter.Fill = opt.HoverColor ?? ColHover;
							painter.Stroke = Stroke.None;
							if ( k == 0 )
								painter.Pie( center, r1, startDeg, partDeg );
							else
								painter.Ring( center, r0, r1, startDeg, partDeg );
						}

						float rm = (r0 + r1) * 0.5f;
						var rp = new Vector2( center.x + cosM * rm, center.y + sinM * rm );
						DrawTextClean( painter, rings[k], new Rect( rp.x - 80f, rp.y - 16f, 160f, 32f ), ringSize, Color.White, 700, TextFlag.Center );
					}
				}
				else
				{
					var bCol = opt.BaseColor ?? (IsSubmenu ? ColSubmenu : ColBlack);
					var hCol = opt.HoverColor ?? ColHover;
					painter.Fill = Color.Lerp( bCol, hCol, sel );
					painter.Stroke = Stroke.None;
					painter.Pie( center, wedgeR, startDeg, partDeg );

					var tp = count == 1
						? center
						: new Vector2( center.x + cosM * (baseR * 0.75f), center.y + sinM * (baseR * 0.75f) );

					var tex = GetIcon( opt.IconPath );
					if ( tex is not null )
					{
						float icoW = Math.Clamp( w * 0.08f, 44f, 88f );
						float icoH = icoW * 0.56f;
						var icoRect = new Rect( tp.x - icoW * 0.5f, tp.y - icoH * 0.78f, icoW, icoH );
						painter.Texture( tex, icoRect, Color.White );
						DrawTextClean( painter, opt.Label, new Rect( tp.x - 90f, tp.y + icoH * 0.25f, 180f, 44f ), MathF.Max( 12f, labelSize - 5f ), Color.White, 800, TextFlag.Center | TextFlag.WordWrap );
					}
					else
					{
						float boxW = Math.Clamp( partDeg * 3.8f, 120f, 240f );
						DrawTextClean( painter, opt.Label, new Rect( tp.x - boxW * 0.5f, tp.y - 34f, boxW, 68f ), labelSize, Color.White, 800, TextFlag.Center | TextFlag.WordWrap );
					}
				}
			}
		}

		// Authentic top-left RP Name + Role slide-in (cl_hud.lua:376-382)
		if ( !IsPaining && !string.IsNullOrEmpty( PlayerName ) )
		{
			float titleSize = Math.Clamp( w * (25f / 640f) * 0.72f, 34f, 56f );
			float tx = w * 0.02f * eased;
			float sxOff = w * 0.0015f;

			DrawTextClean( painter, PlayerName, new Rect( tx + sxOff, h * 0.042f - 32f, 800f, 64f ), titleSize, Color.Black, 800, TextFlag.LeftCenter );
			if ( !string.IsNullOrEmpty( RoleTitle ) )
				DrawTextClean( painter, RoleTitle, new Rect( tx + sxOff, h * 0.098f - 32f, 800f, 64f ), titleSize, Color.Black, 800, TextFlag.LeftCenter );

			DrawTextClean( painter, PlayerName, new Rect( tx, h * 0.04f - 32f, 800f, 64f ), titleSize, PlayerColor, 800, TextFlag.LeftCenter );
			if ( !string.IsNullOrEmpty( RoleTitle ) )
				DrawTextClean( painter, RoleTitle, new Rect( tx, h * 0.095f - 32f, 800f, 64f ), titleSize, RoleColor, 800, TextFlag.LeftCenter );
		}
	}
}
