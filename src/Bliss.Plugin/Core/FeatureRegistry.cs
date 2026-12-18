using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace Bliss.Core
{
    public static class FeatureRegistry
    {
        private sealed class Entry
        {
            public Feature Feature;
            public int Phase;
            public int ConsecutiveErrors;
            public bool Faulted;
            public int StartProblems;
            public double LastMs;
            public double FrameMs, PrevFrameMs, SumMs, MaxMs;
        }

        private const int MaxConsecutiveErrors = 50;
        private static readonly List<Entry> _entries = new List<Entry>();
        private static readonly Stopwatch _sw = new Stopwatch();

        public static IEnumerable<Feature> All => _entries.Select(e => e.Feature);

        public static double LastFrameMs { get; private set; }

        public static T Get<T>() where T : Feature => _entries.Select(e => e.Feature).OfType<T>().FirstOrDefault();

        internal static void Discover()
        {
            var types = Assembly.GetExecutingAssembly().GetTypes()
                .Where(t => typeof(Feature).IsAssignableFrom(t) && !t.IsAbstract);

            foreach (var t in types)
            {
                int phase = t.GetCustomAttribute<PhaseAttribute>()?.Number ?? int.MaxValue;
                if (phase > Phase.Current)
                {
                    Log.Detail($"  skip  {t.Name} (phase {phase})");
                    continue;
                }
                try
                {
                    var f = (Feature)Activator.CreateInstance(t);
                    _entries.Add(new Entry { Feature = f, Phase = phase });
                }
                catch (Exception ex) { Log.ErrorOnce("create:" + t.Name, ex); }
            }

            _entries.Sort((a, b) => a.Phase.CompareTo(b.Phase));
            foreach (var e in _entries)
            {
                var entry = e;
                Log.Problem = _ => entry.StartProblems++;
                int before = e.ConsecutiveErrors;
                Run(e, "init", f => f.Init());
                Log.Problem = null;
                if (e.ConsecutiveErrors > before) e.Faulted = true;
                string note = e.Faulted ? " FAILED, off" : e.StartProblems > 0 ? $" with {e.StartProblems} problem(s)" : "";
                if (note.Length > 0) Log.Info($"  load  {e.Feature.Id} (phase {e.Phase}){note}");
                else Log.Detail($"  load  {e.Feature.Id} (phase {e.Phase})");
            }
        }

        internal static void Update()
        {
            double total = 0;
            foreach (var e in _entries)
            {
                total += e.FrameMs;
                e.PrevFrameMs = e.FrameMs;
                e.SumMs += e.FrameMs;
                if (e.FrameMs > e.MaxMs) e.MaxMs = e.FrameMs;
                e.FrameMs = 0;
            }
            _statFrames++;
            PrevTotalMs = total + _coreMs;
            PrevCoreMs = _coreMs; _coreSum += _coreMs; if (_coreMs > _coreMax) _coreMax = _coreMs; _coreMs = 0;
            _sw.Restart();
            foreach (var e in _entries) Run(e, "update", f => f.Update());
            LastFrameMs = _sw.Elapsed.TotalMilliseconds;
        }

        internal static void LateUpdate()
        {
            _sw.Restart();
            foreach (var e in _entries) Run(e, "late", f => f.LateUpdate());
            LastFrameMs += _sw.Elapsed.TotalMilliseconds;
        }

        internal static void Draw2D()
        {
            _sw.Restart();
            foreach (var e in _entries)
            {
                Render.DrawLayer.SetOwner(e.Feature.Id);
                Run(e, "draw2d", f => f.Draw2D());
            }
            Render.DrawLayer.SetOwner("");
            LastFrameMs += _sw.Elapsed.TotalMilliseconds;
        }

        internal static IEnumerable<string> MenuCards =>
            _entries.Where(e => e.Feature.MenuCard != null).Select(e => e.Feature.MenuCard).Distinct();

        internal static void DrawMenu(string card, Bliss.Menu.Ui ui)
        {
            _menuScratch.Clear();
            foreach (var e in _entries)
                if (e.Feature.MenuCard == card) _menuScratch.Add(e);
            _menuScratch.Sort((a, b) => a.Feature.MenuOrder.CompareTo(b.Feature.MenuOrder));
            foreach (var e in _menuScratch)
            {
                if (e.Faulted)
                {
                    ui.Warning();
                    ui.Tip("Switched off after errors (see LogOutput.log)");
                    ui.Label($"{Title(e.Feature.Id)}: unavailable");
                    continue;
                }
                if (e.StartProblems > 0)
                {
                    ui.Warning();
                    ui.Tip($"{e.StartProblems} part(s) failed to start (see LogOutput.log)");
                    ui.Label($"{Title(e.Feature.Id)}: partly unavailable");
                }
                Run(e, "menu", f => f.DrawMenu(ui));
            }
        }

        private static readonly List<Entry> _menuScratch = new List<Entry>();

        private static string Title(string id) => id.Length == 0 ? id : char.ToUpperInvariant(id[0]) + id.Substring(1);

        internal static void NotifySettingsLoaded()
        {
            foreach (var e in _entries) Run(e, "settings", f => f.OnSettingsLoaded());
        }

        private static void Run(Entry e, string stage, Action<Feature> action)
        {
            if (e.Faulted) return;
            long start = _sw.ElapsedTicks;
            string was = Current;
            Current = e.Feature.Id;
            try
            {
                action(e.Feature);
                e.ConsecutiveErrors = 0;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce($"{e.Feature.Id}.{stage}", ex);
                if (++e.ConsecutiveErrors >= MaxConsecutiveErrors)
                {
                    e.Faulted = true;
                    Log.Error($"{e.Feature.Id} disabled after {MaxConsecutiveErrors} errors in a row. See the first error above.");
                }
            }
            Current = was;
            e.LastMs = (_sw.ElapsedTicks - start) * 1000.0 / Stopwatch.Frequency;
            e.FrameMs += e.LastMs;
        }

        internal static string Current { get; private set; }

        // Cost accounting

        private static int _statFrames;
        private static double _coreMs, _coreSum, _coreMax;
        private static readonly Dictionary<string, Entry> _byId = new Dictionary<string, Entry>();
        private static readonly List<Entry> _sortScratch = new List<Entry>();

        internal static double PrevTotalMs { get; private set; }

        internal static double PrevCoreMs { get; private set; }

        public static long Stamp() => Stopwatch.GetTimestamp();

        public static void AddCost(string id, long since)
        {
            double ms = (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;
            if (_byId.Count == 0) foreach (var e in _entries) _byId[e.Feature.Id] = e;
            if (_byId.TryGetValue(id, out var en)) en.FrameMs += ms;
        }

        internal static void AddCoreCost(long since) => _coreMs += (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;

        internal static string CostReport(int top)
        {
            if (_statFrames == 0) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append("snapshot ").Append((_coreSum / _statFrames).ToString("F3")).Append(" (max ").Append(_coreMax.ToString("F1")).Append(')');
            _sortScratch.Clear();
            _sortScratch.AddRange(_entries);
            _sortScratch.Sort((a, b) => b.SumMs.CompareTo(a.SumMs));
            for (int i = 0; i < _sortScratch.Count && i < top; i++)
            {
                var e = _sortScratch[i];
                if (e.SumMs <= 0) break;
                sb.Append(", ").Append(e.Feature.Id).Append(' ').Append((e.SumMs / _statFrames).ToString("F3"))
                  .Append(" (max ").Append(e.MaxMs.ToString("F1")).Append(')');
            }
            foreach (var e in _entries) { e.SumMs = 0; e.MaxMs = 0; }
            _coreSum = _coreMax = 0;
            _statFrames = 0;
            return sb.ToString();
        }

        internal static string LastFrameBreakdown(int top)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("snapshot ").Append(PrevCoreMs.ToString("F1"));
            _sortScratch.Clear();
            _sortScratch.AddRange(_entries);
            _sortScratch.Sort((a, b) => b.PrevFrameMs.CompareTo(a.PrevFrameMs));
            for (int i = 0; i < _sortScratch.Count && i < top; i++)
            {
                var e = _sortScratch[i];
                if (e.PrevFrameMs < 0.05) break;
                sb.Append(", ").Append(e.Feature.Id).Append(' ').Append(e.PrevFrameMs.ToString("F1"));
            }
            return sb.ToString();
        }
    }
}
