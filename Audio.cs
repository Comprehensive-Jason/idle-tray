using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// Which processes are playing or recording sound right now, from the sessions behind Windows' volume mixer.
// Adapted from RamPilot (MIT), see THIRD-PARTY-NOTICES.md.
internal static class Audio {
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator {}
    // The order of the methods is part of each interface. Methods after the last one used are left out.
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int flow,uint states,out IDevices devices);
    }
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevices {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index,out IDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDevice {
        [PreserveSig] int Activate(ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object made);
    }
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISessionManager {
        [PreserveSig] int GetAudioSessionControl(IntPtr id,uint flags,out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr id,uint flags,out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out ISessions sessions);
    }
    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISessions {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)] out object session);
    }
    [ComImport,Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISession {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name,IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path,IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group,IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out int pid);
    }
    static readonly object gate=new object();
    static readonly Stopwatch age=new Stopwatch();
    static HashSet<int> active;
    static bool logged;
    // Asking takes a few milliseconds, so the modules share one answer for 4 seconds.
    public static bool Playing(IEnumerable<int> pids){
        lock(gate){
            if(active==null || age.Elapsed.TotalSeconds>4){
                try {active=Active();}
                catch(Exception e){ // No sound service, for example.
                    active=new HashSet<int>();
                    if(!logged)Log.Write("Idle Tray","can't tell which apps are playing sound: "+e.Message);
                    logged=true;
                }
                age.Restart();
            }
            foreach(int id in pids)if(active.Contains(id))return true;
            return false;
        }
    }
    static readonly object recordingGate=new object();
    static readonly Stopwatch recordingAge=new Stopwatch();
    static bool? recording;
    static HashSet<int> strangers=new HashSet<int>();
    static bool recordingLogged, asking;
    // Whether an app is using a microphone, or null if that isn't known (yet). For one app only: Superwhisper.
    // Never waits: Windows can take most of a second to answer, and the caller's thread also handles the keyboard.
    // So a call returns the last answer, and asks again in the background once that is maxAge milliseconds old.
    public static bool? Recording(string exe,int maxAge){
        lock(recordingGate){
            long age=recordingAge.IsRunning ? recordingAge.ElapsedMilliseconds : long.MaxValue;
            if(age>=maxAge && !asking){asking=true; ThreadPool.QueueUserWorkItem(delegate {Ask(exe);});}
            return age<maxAge+1500 ? recording : null;
        }
    }
    static void Ask(string exe){
        bool? now=null;
        try {
            var ids=Active(Microphones);
            now=ids.Count>0 && ids.Overlaps(Processes.WithWebViews(exe));
            if(now==false && !ids.SetEquals(strangers)){
                Processes.Renew(); // It may be a process of the app's that is newer than the list.
                now=ids.Overlaps(Processes.WithWebViews(exe));
                strangers=ids;
            }
        }catch(Exception e){
            now=null;
            if(!recordingLogged)Log.Write("Idle Tray","can't tell which apps are recording: "+e.Message);
            recordingLogged=true;
        }
        lock(recordingGate){recording=now; recordingAge.Restart(); asking=false;}
    }
    const int NoInterface=unchecked((int)0x80004002);
    // A microphone that can't be read isn't a silent one, so asking about those fails instead of leaving it out.
    static bool Missed(int result,int flow){
        if(result<0 && flow==Microphones)Marshal.ThrowExceptionForHR(result);
        return result<0;
    }
    public const int Microphones=1, Both=2;
    public static HashSet<int> Active(int flow=Both){
        var found=new HashSet<int>();
        var used=new List<object>();
        try {
            var all=(IDeviceEnumerator)new DeviceEnumerator(); used.Add(all);
            IDevices devices;
            Marshal.ThrowExceptionForHR(all.EnumAudioEndpoints(flow,1,out devices)); used.Add(devices); // The ones plugged in and switched on.
            uint count; if(Missed(devices.GetCount(out count),flow))return found;
            for(uint i=0;i<count;i++){
                IDevice device; object made; ISessions sessions; int n;
                if(Missed(devices.Item(i,out device),flow))continue;
                used.Add(device);
                var iid=typeof(ISessionManager).GUID;
                if(Missed(device.Activate(ref iid,23,IntPtr.Zero,out made),flow))continue;
                used.Add(made);
                if(Missed(((ISessionManager)made).GetSessionEnumerator(out sessions),flow))continue;
                used.Add(sessions);
                if(Missed(sessions.GetCount(out n),flow))continue;
                for(int j=0;j<n;j++){
                    object one; int state, pid;
                    if(Missed(sessions.GetSession(j,out one),flow))continue;
                    used.Add(one);
                    var session=one as ISession;
                    if(session==null){Missed(NoInterface,flow); continue;}
                    if(Missed(session.GetState(out state),flow) || state!=1 || Missed(session.GetProcessId(out pid),flow))continue;
                    found.Add(pid);
                }
            }
        } finally {foreach(var o in used)if(o!=null)Marshal.ReleaseComObject(o);}
        return found;
    }
}
