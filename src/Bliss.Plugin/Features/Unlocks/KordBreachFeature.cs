using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bliss.Core;
using Bliss.Menu;
using Comfort.Common;
using EFT.InventoryLogic;
using EFT.SeasonBP;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;
using Items = Il2CppSystem.Collections.Generic.IReadOnlyDictionary<EFT.InventoryLogic.BattlePassItem, int>;
using Offer = Bliss.Features.Unlocks.SptShop.Offer;

namespace Bliss.Features.Unlocks
{
    [Order(470)]
    public sealed class KordBreachFeature : Feature
    {
        private sealed class Reward
        {
            public BattlePassReward Of;
            public int Page, Cost;
            public bool Mine;
        }

        private static readonly (int Documents, Offer Pack)[] Packs =
        {
            (20, new Offer("6a58a1a4e499e46c0ea3f150", 500)),
            (40, new Offer("6a58a242d3b182f1d025ab0c", 950)),
            (75, new Offer("6a58a2d0429519fc74675ae4", 1680)),
            (250, new Offer("6a58a327e02e6e9eb0767df7", 5000)),
            (500, new Offer("6a58a3615ab69ce9535dd036", 8750)),
        };

        private static readonly List<Reward> _rewards = new List<Reward>();
        private static IEnumerator _work;
        private static string _text = "Kord Breach";
        private static float _nextRead;
        private static int _left;

        public override string Id => "kordbreach";
        public override string MenuCard => "Unlocks";
        public override int MenuOrder => 10;

        private static BattlePassController Pass => SptShop.Profile?.BattlePass;

        public override void Update()
        {
            if (_work == null) return;
            bool more = false;
            try { more = _work.MoveNext(); }
            finally { if (!more) _work = null; }
        }

        // New after every reload
        private static BattlePassController Read()
        {
            _rewards.Clear();
            var pass = Pass;
            if (pass?._battlePasses == null) return null;
            foreach (var season in pass._battlePasses)
                foreach (var page in season._pages)
                    foreach (var r in page._rewards)
                    {
                        int cost = 0;
                        foreach (var kv in r._template.Cost) cost += kv.Value;
                        _rewards.Add(new Reward { Of = r, Page = page.Index, Cost = cost, Mine = r.Claimed });
                    }
            _rewards.Sort((a, b) => a.Page != b.Page ? a.Page.CompareTo(b.Page) : a.Of.Index.CompareTo(b.Of.Index));
            return pass;
        }

        private static int Open(bool all, out Reward first)
        {
            int cost = 0;
            first = null;
            foreach (var r in _rewards)
            {
                if (r.Mine) continue;
                first ??= r;
                if (all || r.Page == first.Page) cost += r.Cost;
            }
            return cost;
        }

        private static IEnumerator Claim(bool all)
        {
            var pass = Read();
            if (pass == null) yield break;
            int cost = Open(all, out var next), page = next?.Page ?? 0, got = 0;
            if (next == null) { MenuSystem.Toast("Every Kord Breach reward is already yours"); yield break; }

            var buying = Buy(cost - Documents(pass));
            while (buying.MoveNext()) yield return null;

            while ((pass = Read()) != null)
            {
                Open(all, out next);
                if (next == null || (!all && next.Page != page)) break;
                var step = pass.ClaimBattlePassReward(next.Of, next.Cost, new Il2CppSystem.Collections.Generic.Dictionary<BattlePassItem, int>().Cast<Items>(), true);
                Task<IResult> run = step.Failed ? null : pass.InventoryController.TryRunNetworkTransaction(step, null).AsManaged();
                while (run != null && !run.IsCompleted) yield return null;
                if (run == null || !run.IsCompletedSuccessfully || !run.Result.Succeed)
                {
                    Log.Warn("Kord Breach: " + (run == null ? step.Error?.ToString() : run.Exception?.GetBaseException().Message ?? run.Result?.Error));
                    MenuSystem.Toast($"Kord Breach stopped after {got} rewards (see log)", error: true);
                    yield break;
                }
                got++;
            }
            MenuSystem.Toast($"Claimed {got} Kord Breach rewards");
        }

        private static IEnumerator Buy(int missing)
        {
            if (missing <= 0) yield break;
            var pass = Pass;
            int want = Documents(pass) + missing;
            SptShop.Run(async () =>
            {
                while (missing > 0)
                {
                    var pick = Array.Find(Packs, p => p.Documents >= missing);
                    if (pick.Pack == null) pick = Packs[^1];
                    if (!await SptShop.Buy(pick.Pack)) return "The shop sold no documents";
                    missing -= pick.Documents;
                }
                return null;
            });

            for (float t = 0f; (SptShop.Working || t < 10f) && Documents(Pass) < want; t += SptShop.Working ? 0f : Time.unscaledDeltaTime) yield return null;
        }

        private static IEnumerator AddDocuments(int count)
        {
            int before = Documents(Pass);
            var buying = Buy(count);
            while (buying.MoveNext()) yield return null;
            int added = Documents(Pass) - before;
            if (added > 0) MenuSystem.Toast($"Added {added} documents");
        }

        private static int Documents(BattlePassController pass) => pass?.UniversalDocuments?.Value ?? 0;

        public override void DrawMenu(Ui ui)
        {
            if (_work == null && Time.unscaledTime >= _nextRead)
            {
                _nextRead = Time.unscaledTime + 1f;
                var pass = Read();
                _left = _rewards.FindAll(r => !r.Mine).Count;
                _text = pass == null || _rewards.Count == 0 ? "Kord Breach"
                    : $"Kord Breach: {_rewards.Count - _left} of {_rewards.Count} rewards, {Documents(pass)} documents";
            }
            ui.Separator();
            ui.Label(SptShop.Reloading ? "Confirm the game's own window first" : "Everything below is saved to your character");
            ui.Label(_text);
            using (ui.Disabled(_work != null || !SptShop.Ready || _rewards.Count == 0))
            {
                ui.Tip("Buys the documents it needs, collect the items from your mail within 2 days");
                int hit = ui.Buttons("Claim next page", "Claim all");
                if (hit >= 0) _work = Claim(hit == 1);
                ui.Tip("To claim in the game's own screen");
                if (ui.Button("Add 500 documents")) _work = AddDocuments(500);
            }
        }
    }
}
