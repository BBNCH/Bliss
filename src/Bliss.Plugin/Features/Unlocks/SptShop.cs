using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using SPTushonka.Common.Http;

namespace Bliss.Features.Unlocks
{
    internal static class SptShop
    {
        public sealed class Offer
        {
            public readonly string Id;
            public readonly int Price;
            public readonly bool Reloads;
            public Offer(string id, int price, bool reloads = false) { Id = id; Price = price; Reloads = reloads; }
        }

        private static Task<string> _job;
        private static volatile bool _reload;
        private static Profile _old;

        public static EftClientBackendSession Session =>
            TarkovApplication.Exist(out var app) ? app.GetClientBackEndSession()?.TryCast<EftClientBackendSession>() : null;

        public static Profile Profile => Session?.Profile;

        public static bool Reloading => _old != null && Bridge.Same(Profile, _old);

        private static bool InRaid => GameState.InRaid && !(GameState.World is HideoutGameWorld);

        public static bool Ready => _job == null && !InRaid && Profile != null && !Reloading;

        public static bool Working => _job != null;

        public static int? Balance
        {
            get
            {
                if (!TarkovApplication.Exist(out var app)) return null;
                var info = app._menuOperation?._expansionsPlayerInfo;
                return info == null ? null : info.TarcoinsCount;
            }
        }

        public static void Run(Func<Task<string>> work)
        {
            if (_job == null) _job = Task.Run(work);
        }

        public static void Tick()
        {
            if (_job == null || !_job.IsCompleted) return;
            var done = _job;
            _job = null;
            if (_reload)
            {
                _reload = false;
                _old = Profile;
                MenuSystem.Close();
            }
            if (done.IsCompletedSuccessfully) { if (done.Result != null) MenuSystem.Toast(done.Result); }
            else
            {
                Log.ErrorOnce("unlocks.shop", done.Exception?.GetBaseException() ?? new Exception("stopped"));
                MenuSystem.Toast("The SPT server refused (see log)", error: true);
            }
        }

        // Requests

        private static async Task<JToken> Ask(string path, JObject body = null)
        {
            if (!path.StartsWith("/v2/shop", StringComparison.Ordinal))
                return JToken.Parse(await RequestHandler.PostJsonAsync(path, (body ?? new JObject()).ToString()).ConfigureAwait(false));

            using var request = RequestHandler.HttpClient.CreateNewHttpRequest(body == null ? HttpMethod.Get : HttpMethod.Post, path);
            if (body != null) request.Content = new StringContent(body.ToString(), Encoding.UTF8, "application/json");
            using var answer = await RequestHandler.HttpClient.HttpClient.SendAsync(request).ConfigureAwait(false);
            answer.EnsureSuccessStatusCode();
            return JToken.Parse(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
        }

        private static async Task<int> Coins() =>
            (int)(await Ask("/v2/shop/api/v1/account/balance").ConfigureAwait(false))["data"]["item"]["balance"];

        public static async Task<bool> Give(int amount)
        {
            int before = await Coins().ConfigureAwait(false);
            await Ask("/client/mail/msg/send", new JObject
            {
                ["dialogId"] = "6723fd51c5924c57ce0ca01e",
                ["type"] = 1,
                ["text"] = $"spt give 69dd0de23dfe95d9e70b5ebb {amount}",
                ["replyTo"] = "",
            }).ConfigureAwait(false);
            return await Coins().ConfigureAwait(false) >= before + amount;
        }

        private static async Task<bool> Afford(int cost)
        {
            int missing = cost - await Coins().ConfigureAwait(false);
            return missing <= 0 || await Give(missing).ConfigureAwait(false);
        }

        public static async Task<bool> Buy(Offer offer, int count = 1)
        {
            if (!await Afford(offer.Price * count).ConfigureAwait(false)) return false;
            var bought = (await Ask("/v2/shop/api/v1/purchase/single", new JObject { ["offerId"] = offer.Id, ["count"] = count }).ConfigureAwait(false))["data"];
            if ((bool?)bought["success"] != true) return false;

            // Tell the game now
            await Ask("/v2/client/shop/purchase/sign", new JObject { ["transactionId"] = bought["transactionId"] }).ConfigureAwait(false);
            if (offer.Reloads) _reload = true;
            return true;
        }

        public static async Task<int> BuyMissing(params Offer[] offers)
        {
            var mine = new HashSet<string>();
            foreach (var look in (JArray)(await Ask("/client/customization/storage").ConfigureAwait(false))["data"]) mine.Add((string)look["id"]);

            var open = new List<Offer>();
            int cost = 0;
            foreach (var offer in offers)
            {
                if (await Owned(offer.Id, mine).ConfigureAwait(false)) continue;
                open.Add(offer);
                cost += offer.Price;
            }
            if (!await Afford(cost).ConfigureAwait(false)) throw new Exception("the server added no TarCoins");
            foreach (var offer in open)
                if (!await Buy(offer).ConfigureAwait(false)) throw new Exception("the shop refused offer " + offer.Id);
            return open.Count;
        }

        private static async Task<bool> Owned(string offer, HashSet<string> mine)
        {
            foreach (var part in (JArray)(await Ask("/v2/shop/api/v1/catalog/" + offer).ConfigureAwait(false))["items"])
            {
                string look = (string)part["customizationId"], inner = (string)part["id"];
                if (look != null ? !mine.Contains(look) : inner != null && !await Owned(inner, mine).ConfigureAwait(false)) return false;
            }
            return true;
        }
    }
}
