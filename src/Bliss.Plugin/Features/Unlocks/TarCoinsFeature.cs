using System.Globalization;
using Bliss.Core;
using Bliss.Menu;
using EFT.Expansions;
using Offer = Bliss.Features.Unlocks.SptShop.Offer;

namespace Bliss.Features.Unlocks
{
    [Order(480)]
    public sealed class TarCoinsFeature : Feature
    {
        public sealed class Config
        {
            public int Thousands = 100;
        }

        private const int MaxRows = 80;

        private static readonly Offer[] Clothing =
        {
            new Offer("6a1dcce9e38e8a06bec54415", 24500),   // PMC Veteran Apparel Pack
            new Offer("6a63456333e78899494ac198", 1020),   // USEC Corsair
            new Offer("6a6346b2964f57808d4971fc", 1020),   // BEAR Watch
            new Offer("6a4b72f9d3daa2e5f2032bfa", 1200),   // Nikita voices
            new Offer("6abe5a23e16b19a11d6865d4", 1000),   // USEC voice Tony
            new Offer("6abe5f0a431a09e79b1a0c11", 1000),   // BEAR voice Den
        };

        private static readonly Offer[] Hideout =
        {
            new Offer("6a96bfbd206a3a67556896fe", 2000, reloads: true),   // Rave
            new Offer("6ae04fcdc7ece3cba3004b54", 1800, reloads: true),   // Your Own Celestial Empire
            new Offer("6ae057c060db0a509b7d8f59", 1800, reloads: true),   // Once Upon a Time in Tarkov
        };

        private static readonly Offer FourRows = new Offer("69c504e2f785a1a63dd307ee", 600, reloads: true);
        private static readonly Offer TwoRows = new Offer("6a46981da1132c0a632db21c", 300, reloads: true);

        private static readonly Config _cfg = new Config();

        public override string Id => "tarcoins";
        public override object Settings => _cfg;
        public override string MenuCard => "Unlocks";
        public override int MenuOrder => 20;

        public override void Update() => SptShop.Tick();

        private static void AddCoins()
        {
            int amount = _cfg.Thousands * 1000;
            SptShop.Run(async () => await SptShop.Give(amount) ? $"Added {Text(amount)} TarCoins" : "The server didn't add the TarCoins (see its Commando chat)");
        }

        private static void AddLooks(Offer[] packs, string done, string nothing) =>
            SptShop.Run(async () => await SptShop.BuyMissing(packs) > 0 ? done : nothing);

        private static void AddRows()
        {
            int room = MaxRows - ExpansionsTooltipHelper.GetPurchasedRows(SptShop.Profile.BonusController);
            if (room < 2) { MenuSystem.Toast("You already have all the shop's stash rows"); return; }
            SptShop.Run(async () =>
            {
                int added = 0;
                if (room >= 4 && await SptShop.Buy(FourRows, room / 4)) added += room / 4 * 4;
                if (room % 4 >= 2 && await SptShop.Buy(TwoRows)) added += 2;
                return added > 0 ? $"Added {added} stash rows" : "The shop sells you no more stash rows";
            });
        }

        internal static string Text(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Label(SptShop.Balance is int coins ? $"TarCoins: {Text(coins)}" : "TarCoins");
            ui.SliderInt("Amount", ref _cfg.Thousands, 1, 500, "k");
            using (ui.Disabled(!SptShop.Ready))
            {
                if (ui.Button("Add TarCoins")) AddCoins();
                ui.Tip("All 60 in the TarCoin shop");
                if (ui.Button("Unlock clothing and voices")) AddLooks(Clothing, "Clothing and voices unlocked", "You already have them all");
                ui.Tip("All 3 in the shop, the last one replaces your current look");
                if (ui.Button("Unlock hideout styles")) AddLooks(Hideout, "Hideout styles unlocked", "You already have them all");
                ui.Tip("Up to the shop's limit of 80 rows");
                if (ui.Button("Add stash rows")) AddRows();
            }
        }
    }
}
