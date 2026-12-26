using LiteDB; using LiteDB.Engine; using System.Text;
namespace Fz;
sealed class Killed : Exception { }
/// Faults shared by both files.
sealed class Ctl { public int Ops, KillAt = -1, FailSyncAt = -1, FailSyncs = 1, FailWriteAt = -1, Syncs, Writes; public bool DieOnFail, Dead, Off = true; public int FailedSyncs, FailedWrites; public Action<string> Sample; public List<string> Trace;
  public void Op(string what) { if (Dead) throw new Killed(); if (Off) return; Ops++; Trace?.Add(what); Sample?.Invoke(what); if (Ops == KillAt) { Dead = true; Trace?.Add("KILL"); throw new Killed(); } } }
sealed class Dev : MemoryStream, IDurableStream {
  struct P { public long Pos; public byte[] B; public long Len; }
  readonly List<P> pend = new(); byte[] dur; readonly Ctl c; readonly string nm; readonly Random r;
  public Dev(byte[] b, Ctl c, string nm, Random r) { base.Write(b, 0, b.Length); base.Position = 0; dur = (byte[])b.Clone(); this.c = c; this.nm = nm; this.r = r; }
  static readonly bool Fsc = Environment.GetEnvironmentVariable("FSCONV") != null;
  public bool DropAll, NoCut; public byte[] Dur() { lock (pend) return (byte[])dur.Clone(); }
  public bool Cut { get { lock (pend) return pend.Any(p => p.B == null && p.Len < dur.Length); } }
  public void FlushToDisk() { lock (pend) { c.Op(nm + " sync"); if (!c.Off) { c.Syncs++; if (Fsc && c.DieOnFail && nm == "D" && pend.Any(p => p.B != null && p.Pos == 0 && p.B.Length == 8192 && p.B[HeaderPage.P_FILE_VERSION] >= 10)) c.FailSyncAt = c.Syncs; if (c.FailSyncAt > 0 && c.Syncs >= c.FailSyncAt && c.Syncs < c.FailSyncAt + c.FailSyncs) {
        var lens = 0; if (!DropAll) dur = Lose(r, true, out lens); var keep = pend.Where(p => p.B == null).Skip(lens).ToList(); pend.Clear(); pend.AddRange(keep); c.FailedSyncs++; c.KillAt = -1; c.Trace?.Add(nm + " SYNC FAILED"); if (c.DieOnFail) { c.DieOnFail = false; c.Dead = true; } throw new IOException("EIO sync"); } }
      var s = new MemoryStream(); s.Write(dur, 0, dur.Length); foreach (var p in pend) Apply(s, p, 0, p.B?.Length ?? 0); s.SetLength(Length); dur = s.ToArray(); pend.Clear(); c.Trace?.Add(nm + " synced"); } }
  static void Apply(MemoryStream s, P p, int o, int n) { if (p.B == null) { s.SetLength(p.Len); return; } if (n == 0) return; if (s.Length < p.Pos + o) s.SetLength(p.Pos + o); s.Position = p.Pos + o; s.Write(p.B, o, n); }
  public override void Write(byte[] b, int o, int n) { lock (pend) { c.Op($"{nm} write {Position}+{n}"); if (!c.Off && ++c.Writes == c.FailWriteAt) { c.FailedWrites++; var m = r.Next(2) == 0 ? 0 : Math.Min(n, 512 * r.Next(0, 1 + n / 512)); if (m > 0) { pend.Add(new P { Pos = Position, B = b.AsSpan(o, m).ToArray() }); base.Write(b, o, m); } c.Trace?.Add(nm + " ENOSPC"); throw new IOException("No space left on device"); }
      pend.Add(new P { Pos = Position, B = b.AsSpan(o, n).ToArray() }); base.Write(b, o, n); } }
  public override void Write(ReadOnlySpan<byte> b) { var x = b.ToArray(); Write(x, 0, x.Length); }
  public override void WriteByte(byte v) => Write(new[] { v }, 0, 1);
  public override void SetLength(long v) { lock (pend) { c.Op($"{nm} len {Length}->{v}"); pend.Add(new P { Len = v }); base.SetLength(v); } }
  public override void Flush() { }
  public byte[] Lose(Random r) { lock (pend) return Lose(r, false, out _); }
  /// Any subset of the sectors written since the last sync; truncations persist in order, a lost one can meet later writes.
  byte[] Lose(Random r, bool failed, out int lens) { var s = new MemoryStream(); s.Write(dur, 0, dur.Length); lens = 0; if (pend.Count == 0) return dur;
    var total = pend.Count(p => p.B == null); lens = NoCut && !failed ? 0 : r.Next(3) switch { 0 => total, 1 => 0, _ => r.Next(total + 1) };
    var mode = r.Next(7); var pr = mode switch { 0 => 0.0, 1 => 1.0, 2 => 0.9, 3 => 0.1, _ => r.NextDouble() }; var sec = r.Next(3) switch { 0 => 4096, 1 => 1 << 20, _ => 512 }; var prefix = mode == 6 ? r.Next(pend.Count + 1) : -1; var li = 0; var i = 0;
    // The file system decides per sector of the file, and writes back the newest content: rarely an older version.
    var keyed = r.Next(2) == 0; var key = r.Next();
    foreach (var p in pend) { if (p.B == null) { if (li++ < lens) Apply(s, p, 0, 0); i++; continue; }
      if (prefix >= 0) { if (i < prefix) Apply(s, p, 0, p.B.Length); else if (i == prefix) Apply(s, p, 0, Math.Min(p.B.Length, 512 * r.Next(1 + p.B.Length / 512))); i++; continue; }
      for (var o = 0; o < p.B.Length;) { var n = (int)Math.Min(p.B.Length - o, sec - (p.Pos + o) % sec); var hit = keyed ? new Random(key ^ (int)((p.Pos + o) / sec * 7919)).NextDouble() < pr : r.NextDouble() < pr; if (hit) Apply(s, p, o, n); o += n; } i++; }
    if (lens == total && s.Length < Length && r.Next(3) == 0) s.SetLength(Length); // length without content
    return s.ToArray(); } }
