using System;

// Programs that are never trimmed and never offered in the "Add an app" menu, even if someone edits them into the registry.
// The first four groups and Glob come from RamPilot (MIT), see THIRD-PARTY-NOTICES.md.
internal static class NeverTouch {
    static readonly string[] exes={
        // Anti-cheat
        "EasyAntiCheat*", "EAAntiCheat*", "BEService*", "BEDaisy*", "BattlEye*", "vgc.exe", "vgtray.exe", "vgk*",
        "FACEIT*", "faceitclient*", "GameGuard*", "GameMon*", "nProtect*", "xigncode*", "x3.xem", "PnkBstr*",
        "mhyprot*", "ACE-*", "SGuard*", "TP3Helper*", "EOSOverlay*", "ricochet*", "atvi-*", "eac_*",
        // Game clients and launchers (their overlays are injected into games)
        "steam.exe", "steamwebhelper.exe", "steamservice.exe", "EpicGamesLauncher*", "EpicWebHelper*",
        "Battle.net*", "Agent.exe", "RiotClient*", "LeagueClient*", "VALORANT*", "EADesktop*", "EABackgroundService*",
        "Origin*.exe", "upc.exe", "UbisoftConnect*", "UplayWebCore*", "GalaxyClient*", "GOG Galaxy*",
        "XboxApp*", "XboxPcApp*", "GamingServices*", "GameBar*", "gamelaunchhelper*", "Rockstar*", "SocialClub*",
        // Security software
        "MsMpEng.exe", "MpDefenderCoreService.exe", "NisSrv.exe", "MsSense.exe", "SecurityHealth*", "smartscreen.exe",
        "avp*.exe", "kav*.exe", "ekrn.exe", "egui.exe", "bdagent*", "vsserv*", "bdservicehost*", "AvastSvc*",
        "AvastUI*", "avgsvc*", "AVGUI*", "mcshield*", "mfe*", "Norton*", "ns.exe", "MBAM*", "mbamtray*",
        "SentinelAgent*", "SentinelUI*", "CSFalcon*", "cyserver*", "cytray*", "SophosUI*", "Sophos*", "WRSA*",
        "ccSvcHst*", "CylanceSvc*", "elastic-agent*", "osqueryd*",
        // Windows-critical
        "System", "Registry", "Idle", "Memory Compression", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe",
        "services.exe", "lsass.exe", "lsaiso.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe", "audiodg.exe",
        "explorer.exe", "sihost.exe", "ctfmon.exe", "conhost.exe",
        "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe", "TextInputHost.exe", "Taskmgr.exe", "ApplicationFrameHost.exe",
        // Mice, keyboards, and shortcuts: they must react at once
        "logioptionsplus_agent*", "LogiPluginService*", "lghub*", "Razer*", "AutoHotkey*", "espanso*", "PowerToys*",
        // Shared by many programs, so the name says nothing about which one it is
        "electron.exe", "msedgewebview2.exe", "node.exe", "python*", "java*", "dotnet.exe", "powershell.exe", "pwsh.exe", "cmd.exe",
        "IdleTray.exe"
    };
    static readonly string[] folders={
        @"\steamapps\", @"\Epic Games\", @"\Riot Games\", @"\Battle.net\", @"\EA Games\", @"\Origin Games\",
        @"\Ubisoft Game Launcher\games\", @"\GOG Galaxy\Games\", @"\XboxGames\", @"\WindowsApps\Microsoft.Gaming",
        Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\"
    };
    public static bool Exe(string exe){return String.IsNullOrEmpty(exe) || Array.Exists(exes,p=>Glob(p,exe));}
    public static bool Path(string path){return Array.Exists(folders,f=>path.IndexOf(f,StringComparison.OrdinalIgnoreCase)>=0);}
    // Ignores case; * is any run of characters and ? is one.
    static bool Glob(string pattern,string text){
        int p=0, t=0, star=-1, mark=0;
        while(t<text.Length){
            if(p<pattern.Length && (pattern[p]=='?' || Char.ToUpperInvariant(pattern[p])==Char.ToUpperInvariant(text[t]))){p++; t++;}
            else if(p<pattern.Length && pattern[p]=='*'){star=p++; mark=t;}
            else if(star>=0){p=star+1; t=++mark;}
            else return false;
        }
        while(p<pattern.Length && pattern[p]=='*')p++;
        return p==pattern.Length;
    }
}
