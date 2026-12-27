namespace ZCity;

public sealed partial class ZBotController : Component
{
	[ConVar( "zb_sandbox_combat", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool SandboxCombat { get; set; } = false;

	[ConVar( "zb_bot_pacify", ConVarFlags.Replicated | ConVarFlags.Server )]
	public static bool BotsPacified { get; set; } = false;

	[ConCmd( "zcity_bot_combat" )]
	public static void CmdToggleSandboxCombat()
	{
		if ( !Networking.IsHost ) return;
		Server_ToggleSandboxCombat();
	}

	public ZBotState State { get; private set; } = ZBotState.Patrol;
}
