using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Bliss.Core
{
    public static class FeatureRegistry
    {
        private sealed class Entry
        {
            public Feature Feature;
            public int ConsecutiveErrors;
            public bool Faulted;
            public int StartProblems;
        }

        private const int MaxConsecutiveErrors = 50;
        private static readonly List<Entry> _entries = new List<Entry>();

        public static IEnumerable<Feature> All => _entries.Select(e => e.Feature);

        public static T Get<T>() where T : Feature => _entries.Select(e => e.Feature).OfType<T>().FirstOrDefault();

        internal static string Current { get; private set; }

        internal static void Discover()
        {
            var types = Assembly.GetExecutingAssembly().GetTypes()
                .Where(t => typeof(Feature).IsAssignableFrom(t) && !t.IsAbstract)
                .OrderBy(t => t.GetCustomAttribute<OrderAttribute>()?.Number ?? int.MaxValue);

            foreach (var t in types)
            {
                try { _entries.Add(new Entry { Feature = (Feature)Activator.CreateInstance(t) }); }
                catch (Exception ex) { Log.ErrorOnce("create:" + t.Name, ex); }
            }

            foreach (var e in _entries)
            {
                var entry = e;
                Log.Problem = _ => entry.StartProblems++;
                int before = e.ConsecutiveErrors;
                Run(e, "init", f => f.Init());
                Log.Problem = null;
                if (e.ConsecutiveErrors > before) e.Faulted = true;
                if (e.Faulted) Log.Info($"{e.Feature.Id} couldn't start and stays off");
                else if (e.StartProblems > 0) Log.Info($"{e.Feature.Id} started with {e.StartProblems} problem(s)");
            }
        }

        internal static void Update()
        {
            foreach (var e in _entries) Run(e, "update", f => f.Update());
        }

        internal static void LateUpdate()
        {
            foreach (var e in _entries) Run(e, "late", f => f.LateUpdate());
        }

        internal static void Draw2D()
        {
            foreach (var e in _entries)
            {
                Render.DrawLayer.SetOwner(e.Feature.Id);
                Run(e, "draw2d", f => f.Draw2D());
            }
            Render.DrawLayer.SetOwner("");
        }

        internal static void NotifySettingsLoaded()
        {
            foreach (var e in _entries) Run(e, "settings", f => f.OnSettingsLoaded());
        }

        private static void Run(Entry e, string stage, Action<Feature> action)
        {
            if (e.Faulted) return;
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
        }

        // Menu cards

        internal static IEnumerable<string> MenuCards =>
            _entries.Where(e => e.Feature.MenuCard != null).Select(e => e.Feature.MenuCard).Distinct();

        private static readonly List<Entry> _menuScratch = new List<Entry>();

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

        private static string Title(string id) => id.Length == 0 ? id : char.ToUpperInvariant(id[0]) + id.Substring(1);
    }
}
