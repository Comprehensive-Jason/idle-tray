// When it is safe to pause: 10 quiet seconds after a dictation, or 30 after a lock, an unlock, a resume, or (after a longer wait) a start.
// Times are monotonic milliseconds. No dictation content enters this class.
internal sealed class Cycle {
    const long AfterDictation = 10000, AfterRest = 30000, GiveUp = 90000, ReportLimit = 600000, OldestAnswer = 3000;
    // Every 5 minutes Superwhisper sends its page the list of installed apps, icons included, and saves it to a file.
    // A paused page can't take it, and some of the copies then stay in the memory of WebView's browser process for good,
    // even after the page runs again. So the page has to be awake when the list comes.
    const long AfterCatchUp = 10000;
    const long ListEvery = 300000, ListLead = 5000, ListLate = 15000, ListTaken = 3000;
    public const long CatchUpEvery = 900000; // For when the list stops coming on time.
    public const long AfterStart = 90000; // A transcript may have been on its way already, and the longest take about 50 seconds.
    public bool Held, Waiting, History, Paste, Resting, CatchingUp;
    long released, quiet, recordingAt, reported, notBefore;
    bool recording; // There is a recording whose report hasn't come yet. Outlives Cancel.
    bool tail;      // Superwhisper keeps the microphone for some seconds after the report. That isn't a new recording.
    uint baseline;
    public bool Recording { get { return recording; } }
    public bool Listening { get { return recording || tail; } } // Whether Listen needs to be told about the microphone.
    public void Cancel() { Held = Waiting = History = Paste = Resting = CatchingUp = false; }
    public void Forget() { Cancel(); recording = tail = false; } // Superwhisper closed, or its switch is off.
    // What the microphone is doing. A report that never comes (cancelled, or no words) stops counting 10 minutes
    // after the microphone was last in use.
    public void Listen(long now, bool? inUse) {
        // A recording can start without its shortcut being seen, such as before this program did.
        if (inUse == false && now - reported >= OldestAnswer) tail = false; // An answer that is surely from after the report.
        if (inUse == true && !tail) recording = true;
        if (inUse != false) recordingAt = now;
        else if (now - recordingAt >= ReportLimit) recording = false;
    }
    public void Down(bool toggle, long now = 0) {
        if (Held) return;
        Cancel();
        Held = !toggle;
        recording = true;
        tail = false;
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
        tail = true;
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
        if (inUse || recording) quiet = now;
        if (!History || !Paste || now - quiet < AfterDictation) return false;
        Cancel();
        return true;
    }
    // Pause without a dictation, once nothing has used Superwhisper for a while.
    public void Rest(long now, long atLeast = 0) {
        Cancel();
        Resting = true;
        quiet = now;
        if (now + atLeast > notBefore) notBefore = now + atLeast;
    }
    // Whether the next list is about to come, or the last one has only just come. Goes by the age of its file, and by how
    // long Superwhisper has run: the first list comes half a minute after its start, but the second 5 minutes after it.
    public static bool ListNear(long age, long running) {
        return age >= 0 && age < ListTaken || ListDue(age) || ListDue(running);
    }
    static bool ListDue(long since) { return since >= ListEvery - ListLead && since < ListEvery + ListLate; }
    // Awake only to take the list. Any use in the meantime makes it wait the full 30 seconds.
    public void CatchUp(long now) {
        Cancel();
        Resting = CatchingUp = true;
        quiet = now - (AfterRest - AfterCatchUp);
    }
    public bool RestReady(long now, bool inUse) {
        if (!Resting) return false;
        if (inUse || recording) quiet = now;
        if (now - quiet < AfterRest || now < notBefore) return false;
        Cancel();
        return true;
    }
}
