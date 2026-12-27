namespace ZCity;

public sealed class ZNotifyEntry
{
	public string Text { get; init; }
	public ZNotifyTone Tone { get; init; }
	public float CreatedAt { get; set; }
	public float StartedAt { get; set; }
	public float Duration { get; set; }
	public string Key { get; init; }
	public bool Frozen { get; set; }
	public string FrozenText { get; set; }
}

public sealed class ZChatEntry
{
	public string Sender { get; init; }
	public string Text { get; init; }
	public ZChatChannel Channel { get; init; }
	public Color Color { get; init; }
	public float CreatedAt { get; init; }
	public bool IsWhisper { get; init; }
	public bool IsBerserk { get; init; }
	public bool IsFurry { get; init; }
}

/// <summary>
/// Client-local diegetic Z-City FIFO inner-thought notification feed & 100-line chat buffer
/// (sh_notification.lua:128-376, cl_zchat.lua:327-425).
/// </summary>
public static class ZNotify
{
	public static List<ZNotifyEntry> Messages { get; } = new();
	public static List<ZChatEntry> Chat { get; } = new();
	public static Dictionary<string, float> Cooldowns { get; } = new();
	public static Dictionary<string, float> ChatCooldowns { get; } = new();

	public static ZNotifyEntry Current => Messages.Count > 0 ? Messages[0] : null;
	public static int Version { get; private set; }
	public static int ChatVersion { get; private set; }

	public static Color ToneToColor( ZNotifyTone tone ) => tone switch
	{
		ZNotifyTone.Warn => new Color( 0.96f, 0.78f, 0.32f ),
		ZNotifyTone.Danger => new Color( 0.95f, 0.30f, 0.28f ),
		ZNotifyTone.Good => new Color( 0.45f, 0.88f, 0.55f ),
		ZNotifyTone.Info => new Color( 0.55f, 0.80f, 0.96f ),
		ZNotifyTone.Traitor => new Color( 0.92f, 0.22f, 0.22f ),
		_ => new Color( 0.88f, 0.88f, 0.88f )
	};

	public static void PushLocal( string text, ZNotifyTone tone = ZNotifyTone.Neutral, float duration = 4.5f, string key = null, float cooldown = 0f )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return;
		if ( float.IsNaN( duration ) || float.IsInfinity( duration ) || duration <= 0.1f ) duration = 4.5f;
		if ( float.IsNaN( cooldown ) || float.IsInfinity( cooldown ) || cooldown < 0f ) cooldown = 0f;

		float now = Time.Now;
		if ( !string.IsNullOrEmpty( key ) )
		{
			if ( cooldown > 0f && Cooldowns.TryGetValue( key, out var next ) )
			{
				// Ignore stale future timestamps left over from a previous scene session
				if ( next <= now + cooldown + 60f && now < next )
					return;
			}
			if ( cooldown > 0f )
				Cooldowns[key] = now + cooldown;
			Messages.RemoveAll( m => m is null || m.Key == key );
		}

		bool isFirst = Messages.Count == 0;
		Messages.Add( new ZNotifyEntry
		{
			Text = text,
			Tone = tone,
			CreatedAt = now,
			StartedAt = isFirst ? now : 0f,
			Duration = duration,
			Key = key ?? ""
		} );

		if ( Messages.Count > 16 )
			Messages.RemoveRange( 1, Messages.Count - 16 );

		Version++;
	}

	/// <summary>
	/// Otrub / death mid-typewriter cutoff (sh_notification.lua:128-147, 302-312):
	/// drops pending queued notifications and freezes the currently typing line with "-" for 2s before archiving to chat.
	/// </summary>
	public static void CutoffActive( string revealedText )
	{
		if ( Messages.Count == 0 ) return;
		var cur = Messages[0];
		if ( Messages.Count > 1 )
			Messages.RemoveRange( 1, Messages.Count - 1 );

		if ( cur is null || string.IsNullOrWhiteSpace( revealedText ) )
		{
			Messages.Clear();
			Version++;
			return;
		}

		float now = Time.Now;
		cur.Frozen = true;
		cur.FrozenText = revealedText.TrimEnd() + "-";
		cur.StartedAt = now;
		cur.CreatedAt = now;
		cur.Duration = 2.0f;
		Version++;
	}

	public static void Prune()
	{
		float now = Time.Now;
		int nullRemoved = Messages.RemoveAll( m => m is null || now < m.CreatedAt - 1f );
		bool changed = nullRemoved > 0;

		if ( Messages.Count > 0 )
		{
			var cur = Messages[0];
			// #437 #8: Pause FIFO expiry during Role Intro so spawn/role thoughts aren't dropped unseen
			if ( !cur.Frozen && now < ZPlayer.RoleIntroUntil )
			{
				cur.StartedAt = now;
				cur.CreatedAt = now;
			}
			else if ( cur.StartedAt <= 0f || cur.StartedAt > now + 1f )
			{
				cur.StartedAt = now;
				cur.CreatedAt = now;
				changed = true;
			}
			else if ( now - cur.StartedAt > cur.Duration + 0.8f )
			{
				Messages.RemoveAt( 0 );
				if ( Messages.Count > 0 )
				{
					Messages[0].StartedAt = now;
					Messages[0].CreatedAt = now;
				}
				changed = true;
			}
		}

		if ( changed ) Version++;

		int chatRemoved = Chat.RemoveAll( c => c is null || now < c.CreatedAt - 1f );
		if ( chatRemoved > 0 ) ChatVersion++;

		if ( Cooldowns.Count > 32 )
		{
			List<string> stale = null;
			foreach ( var kv in Cooldowns )
			{
				if ( now >= kv.Value || kv.Value > now + 300f )
				{
					stale ??= new();
					stale.Add( kv.Key );
				}
			}
			if ( stale is not null )
			{
				foreach ( var k in stale ) Cooldowns.Remove( k );
			}
		}
		if ( ChatCooldowns.Count > 32 )
		{
			List<string> stale = null;
			foreach ( var kv in ChatCooldowns )
			{
				if ( now >= kv.Value || kv.Value > now + 300f )
				{
					stale ??= new();
					stale.Add( kv.Key );
				}
			}
			if ( stale is not null )
			{
				foreach ( var k in stale ) ChatCooldowns.Remove( k );
			}
		}
	}

	public static void ResetKey( string key )
	{
		if ( !string.IsNullOrEmpty( key ) ) Cooldowns.Remove( key );
	}

	public static void Clear()
	{
		Messages.Clear();
		Cooldowns.Clear();
		Version++;
	}

	public static void ClearAll()
	{
		Messages.Clear();
		Cooldowns.Clear();
		ChatCooldowns.Clear();
		Chat.Clear();
		Version++;
		ChatVersion++;
	}

	/// <summary>
	/// Sends a color-coded system/gameplay/UI notice strictly to the chat box (never into the character inner-thought typewriter).
	/// </summary>
	public static void PushSystemChatLocal( string text, ZNotifyTone tone = ZNotifyTone.Neutral, bool silent = true, string key = null, float cooldown = 0f )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return;
		if ( float.IsNaN( cooldown ) || float.IsInfinity( cooldown ) || cooldown < 0f ) cooldown = 0f;

		if ( !string.IsNullOrEmpty( key ) && cooldown > 0f )
		{
			float now = Time.Now;
			if ( ChatCooldowns.TryGetValue( key, out var next ) && next <= now + cooldown + 60f && now < next )
				return;
			ChatCooldowns[key] = now + cooldown;
		}

		PushChatLocal( "", text, ZChatChannel.System, ToneToColor( tone ), silent: silent );
	}

	public static void PushChatLocal( string sender, string text, ZChatChannel channel, Color color,
		bool isWhisper = false, bool isBerserk = false, bool isFurry = false, bool silent = false )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return;
		sender ??= "";

		Chat.Add( new ZChatEntry
		{
			Sender = sender,
			Text = text,
			Channel = channel,
			Color = color,
			CreatedAt = Time.Now,
			IsWhisper = isWhisper,
			IsBerserk = isBerserk,
			IsFurry = isFurry
		} );
		if ( Chat.Count > 100 )
			Chat.RemoveRange( 0, Chat.Count - 100 );
		ChatVersion++;

		// Authentic Z-City chat blip (cl_zchat.lua:425 common/talk.wav) + walkie-talkie RX beep (weapon_walkie_talkie.lua:111,117)
		if ( !silent && !Application.IsDedicatedServer )
		{
			if ( channel == ZChatChannel.Radio )
				ZPlayerVoice.PlayRadioTextBeep( false, Vector3.Zero );
			else
				ZMath.PlayChatTalk();
		}
	}
}
