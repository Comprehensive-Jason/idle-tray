// When it is safe to pause: 10 quiet seconds after a dictation, or 30 quiet seconds after a start, an unlock, or a resume.
// Times are monotonic milliseconds. No dictation content enters this class.
internal sealed class Cycle {
    const long AfterDictation = 10000, AfterRest = 30000, GiveUp = 90000, ReportLimit = 600000, Tail = 10000;
    public bool Held, Waiting, History, Paste, Resting;
    long released, quiet, recordingAt, reported = -Tail;
    bool recording; // There is a recording whose report hasn't come yet. Outlives Cancel.
    uint baseline;
    public bool Recording { get { return recording; } }
    public void Cancel() { Held = Waiting = History = Paste = Resting = false; }
    public void Forget() { Cancel(); recording = false; } // Superwhisper closed, or its switch is off.
    // What the microphone is doing. A report that never comes (cancelled, or no words) stops counting 10 minutes
    // after the microphone was last in use.
    public void Listen(long now, bool? inUse) {
        // A recording can start without its shortcut being seen, such as before this program did.
        // Superwhisper keeps the microphone for a few seconds after the report, which isn't a new one.
        if (inUse == true && now - reported >= Tail) recording = true;
        if (inUse != false) recordingAt = now;
        else if (now - recordingAt >= ReportLimit) recording = false;
    }
    public void Down(bool toggle, long now = 0) {
        if (Held) return;
        Cancel();
        Held = !toggle;
        recording = true;
        recordingAt = now;
    }
    public void Up(long now, uint sequence) {
        if (!Held) return;
        Held = false;
        Waiting = true;
        released = quiet = recordingAt = now;
        baseline = sequence;
    }
    public void Completed(long now) {
        recording = false;
        quiet = reported = now;
        if (Waiting) History = true;
    }
    // After 90 seconds without a paste, Waiting ends and the page stays awake.
    public bool Ready(long now, uint sequence, bool inUse) {
        if (!Waiting) return false;
        if (now - released >= GiveUp) { Cancel(); return false; }
        // The clipboard's number is 0 until the first copy after Windows starts. A later 0 means Windows wouldn't say.
        if (sequence != baseline && sequence != 0) {
            Paste = true;
            baseline = sequence;
            quiet = now;
        }
        if (inUse) quiet = now;
        if (!History || !Paste || now - quiet < AfterDictation) return false;
        Cancel();
        return true;
    }
    // Pause without a dictation, once nothing has used Superwhisper for a while.
    public void Rest(long now) { Cancel(); Resting = true; quiet = now; }
    public bool RestReady(long now, bool inUse) {
        if (!Resting) return false;
        if (inUse || recording) quiet = now;
        if (now - quiet < AfterRest) return false;
        Cancel();
        return true;
    }
}
