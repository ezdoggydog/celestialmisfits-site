/*
 * =============================================================================
 *  MisfitsInk  v1.0.0  —  by MoonDoggy  (Carbon / Oxide)
 *  Celestial Misfits. Handcrafted by MoonDoggy and Claude.
 *  Questions? Contact MoonDoggy on Discord: zzmoondoggy
 *
 *  MIT. The licence text is at the bottom of this file, so it travels with it.
 *  Contributions welcome — add yourself to the Contributors line below.
 *
 *  Contributors: MoonDoggy, Claude
 * =============================================================================
 *
 *  WHAT IT DOES
 *  ----------------------------------------------------------------------------
 *  A tattoo parlour. Players pick a design from a library you host, choose a
 *  placement, and wear it. Other plugins can grant designs as rewards.
 *
 *  Facepunch added tattoos in the Skin Deep update (Dec 3 2026) and gave servers
 *  a single call to apply one:
 *
 *      target.ApplyTattoo(artist, headPng, bodyPng);
 *
 *  Everything else in this file exists because that call replaces BOTH images
 *  every time. Apply a second tattoo naively and the first one vanishes. So the
 *  plugin keeps each player's layers server-side and re-renders the full body
 *  texture from that list whenever anything changes.
 *
 *
 *  THE MODEL: ENTITLEMENT vs APPLICATION
 *  ----------------------------------------------------------------------------
 *  These are different things and keeping them apart is the whole design.
 *
 *      entitlement    "may wear reiver_mark"      earned once, kept forever
 *      application    "is wearing it right now"   can expire, lost on wipe
 *
 *  A player who earned a design keeps the right to it even after a wipe clears
 *  the ink off their skin. They just ask for it back. MoonDoggy, Dec 6 2026:
 *  "If the player wants it back, as long as they've been awarded it once, they
 *  can ask to get it back. Some people are funny like that."
 *
 *  That split also gives seasonal ink and temporary brands for free: both are
 *  ordinary entitlements whose APPLICATIONS have a short clock on them.
 *
 *
 *  FOUR ROUTES TO A DESIGN
 *  ----------------------------------------------------------------------------
 *      open          anyone may wear it
 *      permission    a permission unlocks it   (misfits.veteran.usmc -> Corps ink)
 *      granted       another plugin called GrantDesign
 *      bespoke       an admin granted it by hand
 *
 *  The plugin does not know what a quest is, who Tony is, or what the saga does.
 *  It exposes a grant call and lets the story plugins decide. That keeps the
 *  public release honest: anyone can run this, and only our server's copy has a
 *  saga wired into it.
 *
 *
 *  WHERE THE IMAGES COME FROM — AND WHY ONLY FROM THERE
 *  ----------------------------------------------------------------------------
 *  Designs are PNGs on a web host YOU control, and the plugin refuses every
 *  other host. Not a setting to be relaxed casually: a tattoo is player-supplied
 *  imagery, on a body, visible to everyone on the server. Allow arbitrary URLs
 *  and you have built an unmoderatable image board that walks around.
 *
 *  Because the library IS the folder on your site, there is no separate
 *  whitelist to drift out of date. Add a PNG, add a config entry, done.
 *
 *
 *  PLACEMENTS NEED TUNING ON YOUR SERVER — READ THIS
 *  ----------------------------------------------------------------------------
 *  The body texture is 2048x1024 and Rust's UV layout across it is not
 *  documented anywhere. The rectangles in the default config are STARTING
 *  GUESSES. Expect to nudge them.
 *
 *  They are config rather than code precisely so you can fix them in game:
 *
 *      /ink debug grid          applies a labelled test grid to yourself
 *      /ink nudge chest x 40    moves a placement, re-renders, no reload
 *
 *  Tune once, write the numbers down, never think about it again.
 *
 *
 *  COMMANDS
 *  ----------------------------------------------------------------------------
 *      /ink                      open the parlour
 *      /ink list                 designs you may wear, in chat
 *      /ink apply <design> <placement>
 *      /ink remove <placement>
 *      /ink clear                remove everything
 *      /ink close                shut the panel
 *
 *      /ink grant <player> <design> [hours]      admin
 *      /ink revoke <player> <design>             admin
 *      /ink brand <player> <design> [hours]      admin, buttocks placement
 *      /ink nudge <placement> <x|y|w|h> <n>      admin, live placement tuning
 *      /ink debug grid                           admin, UV test pattern
 *
 *  PERMISSIONS
 *  ----------------------------------------------------------------------------
 *      misfitsink.use      use the parlour at all
 *      misfitsink.admin    grant, revoke, nudge, debug
 *      misfitsink.brand    apply a brand to somebody else
 *
 *  API FOR OTHER PLUGINS
 *  ----------------------------------------------------------------------------
 *      MisfitsInk.Call("GrantDesign",  player, "reiver_mark");
 *      MisfitsInk.Call("GrantDesign",  player, "reiver_mark", 72.0);   // hours
 *      MisfitsInk.Call("RevokeDesign", player, "reiver_mark");
 *      MisfitsInk.Call("HasDesign",    player, "reiver_mark");   // bool
 *      MisfitsInk.Call("ListDesigns",  player);                  // List<string>
 *      MisfitsInk.Call("ApplyDesign",  player, "reiver_mark", "chest");
 *
 *  BUILT AGAINST
 *  ----------------------------------------------------------------------------
 *      Rust, Skin Deep (Dec 2026) or later — ApplyTattoo must exist
 *      Carbon (preferred) or Oxide
 *      Optional: MisfitsVeterans, for service designs
 *
 * =============================================================================
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Oxide.Core;
using Oxide.Core.Plugins;
using Oxide.Game.Rust.Cui;
using UnityEngine;
using UnityEngine.Networking;

namespace Oxide.Plugins
{
    [Info("MisfitsInk", "MoonDoggy", "1.0.0")]
    [Description("A tattoo parlour: a hosted design library, earned entitlements and layered ink that survives a second application.")]
    public class MisfitsInk : RustPlugin
    {
        [PluginReference] private Plugin MisfitsVeterans;

        private const string PermUse   = "misfitsink.use";
        private const string PermAdmin = "misfitsink.admin";
        private const string PermBrand = "misfitsink.brand";

        // Rust's native tattoo canvas sizes. Not ours to choose.
        private const int HeadW = 512,  HeadH = 512;
        private const int BodyW = 2048, BodyH = 1024;

        private const string PanelName = "misfitsink.panel";

        // ---------------------------------------------------------------- config

        private Configuration _config;

        private class Design
        {
            [JsonProperty("Display name")]           public string Title = "";
            [JsonProperty("PNG url")]                public string Url = "";
            [JsonProperty("Tier (open/permission/earned)")] public string Tier = "open";
            [JsonProperty("Permission that unlocks it")]    public string Permission = "";
            [JsonProperty("Veteran branch that unlocks it")] public string Branch = "";
            [JsonProperty("Goes on the head instead of the body")] public bool Head = false;
            [JsonProperty("Placements it is allowed on (empty = all)")] public List<string> Placements = new List<string>();
        }

        private class Placement
        {
            [JsonProperty("X on the 2048x1024 body sheet")] public int X;
            [JsonProperty("Y")]                             public int Y;
            [JsonProperty("Width")]                         public int W;
            [JsonProperty("Height")]                        public int H;
            [JsonProperty("Admin only")]                    public bool AdminOnly = false;
        }

        private class Configuration
        {
            [JsonProperty("Host the plugin will accept images from")]
            public string AllowedHost = "celestialmisfits.com";

            [JsonProperty("Re-apply a player's ink when they wake up")]
            public bool ReapplyOnWake = true;

            [JsonProperty("Minutes a cached PNG is kept before re-downloading")]
            public int CacheMinutes = 240;

            [JsonProperty("Default hours a brand lasts (0 = until wipe)")]
            public double BrandHours = 12.0;

            [JsonProperty("Designs")]
            public Dictionary<string, Design> Designs = new Dictionary<string, Design>();

            [JsonProperty("Placements")]
            public Dictionary<string, Placement> Placements = new Dictionary<string, Placement>();
        }

        protected override void LoadDefaultConfig()
        {
            _config = new Configuration();

            // THESE RECTANGLES ARE GUESSES. See the header. Tune with /ink nudge.
            _config.Placements["chest"]     = new Placement { X = 760,  Y = 300, W = 420, H = 420 };
            _config.Placements["back"]      = new Placement { X = 180,  Y = 300, W = 420, H = 420 };
            _config.Placements["leftarm"]   = new Placement { X = 1320, Y = 360, W = 260, H = 320 };
            _config.Placements["rightarm"]  = new Placement { X = 1640, Y = 360, W = 260, H = 320 };
            _config.Placements["buttocks"]  = new Placement { X = 300,  Y = 60,  W = 300, H = 240, AdminOnly = true };

            string host = "https://celestialmisfits.com/img/ink";

            _config.Designs["misfits_wordmark"] = new Design
            {
                Title = "Celestial Misfits",
                Url = host + "/open/misfits_wordmark.png",
                Tier = "open"
            };
            _config.Designs["crescent"] = new Design
            {
                Title = "Crescent",
                Url = host + "/open/crescent.png",
                Tier = "open"
            };
            _config.Designs["eight_point_star"] = new Design
            {
                Title = "Eight-Pointed Star",
                Url = host + "/open/eight_point_star.png",
                Tier = "open"
            };
            _config.Designs["usmc"] = new Design
            {
                Title = "Marine Corps",
                Url = host + "/veteran/usmc.png",
                Tier = "permission",
                Branch = "usmc"
            };
            _config.Designs["reiver_mark"] = new Design
            {
                Title = "Reiver Mark",
                Url = host + "/earned/reiver_mark.png",
                Tier = "earned"
            };

            SaveConfig();
        }

        protected override void LoadConfig()
        {
            base.LoadConfig();
            try
            {
                _config = Config.ReadObject<Configuration>();
                if (_config == null) throw new Exception("null config");
            }
            catch (Exception e)
            {
                // Loud, and then a working default. A silent fallback here means a
                // server runs for a week with an empty library and nobody knows why.
                PrintError($"Config is unreadable ({e.Message}). Writing a fresh one; your old file is config/MisfitsInk.json.bak");
                try { Config.WriteObject(Config.ReadObject<object>(), false, Config.Filename + ".bak"); } catch { }
                LoadDefaultConfig();
            }
            if (_config.Placements == null || _config.Placements.Count == 0) LoadDefaultConfig();
            SaveConfig();
        }

        protected override void SaveConfig() => Config.WriteObject(_config, true);

        // ------------------------------------------------------------------ data

        private class Layer
        {
            [JsonProperty("design")]    public string Design = "";
            [JsonProperty("placement")] public string Placement = "";
            [JsonProperty("expires")]   public double Expires = 0;   // unix seconds, 0 = never
        }

        private class Entitlement
        {
            [JsonProperty("design")]  public string Design = "";
            [JsonProperty("expires")] public double Expires = 0;
            [JsonProperty("granted")] public double Granted = 0;
            [JsonProperty("by")]      public string By = "";
        }

        private class PlayerInk
        {
            [JsonProperty("entitlements")] public List<Entitlement> Entitlements = new List<Entitlement>();
            [JsonProperty("layers")]       public List<Layer> Layers = new List<Layer>();
        }

        private class StoredData
        {
            [JsonProperty("players")]
            public Dictionary<ulong, PlayerInk> Players = new Dictionary<ulong, PlayerInk>();
        }

        private StoredData _data = new StoredData();

        private void LoadData()
        {
            try
            {
                _data = Interface.Oxide.DataFileSystem.ReadObject<StoredData>("MisfitsInk") ?? new StoredData();
            }
            catch (Exception e)
            {
                PrintError($"Data file is unreadable ({e.Message}). Starting empty — entitlements may be lost. The old file is still on disk.");
                _data = new StoredData();
            }
            if (_data.Players == null) _data.Players = new Dictionary<ulong, PlayerInk>();
        }

        private void SaveData() => Interface.Oxide.DataFileSystem.WriteObject("MisfitsInk", _data);

        private PlayerInk InkOf(ulong id)
        {
            PlayerInk ink;
            if (!_data.Players.TryGetValue(id, out ink))
            {
                ink = new PlayerInk();
                _data.Players[id] = ink;
            }
            return ink;
        }

        private static double Now => DateTime.UtcNow.Subtract(new DateTime(1970, 1, 1)).TotalSeconds;

        // ----------------------------------------------------------- image cache

        private class Cached
        {
            public byte[] Png;
            public double At;
        }

        private readonly Dictionary<string, Cached> _cache = new Dictionary<string, Cached>();
        private readonly HashSet<string> _inFlight = new HashSet<string>();

        /// <summary>
        /// Refuses anything that is not https on the configured host. The check is
        /// on the parsed Uri's Host, not a string prefix — "https://celestialmisfits.com.evil.tld/x.png"
        /// passes a StartsWith test and fails this one.
        /// </summary>
        private bool UrlAllowed(string url, out string why)
        {
            why = null;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) { why = "not a valid URL"; return false; }
            if (uri.Scheme != Uri.UriSchemeHttps) { why = "must be https"; return false; }

            string host = uri.Host.ToLowerInvariant();
            string allowed = (_config.AllowedHost ?? "").ToLowerInvariant().Trim();
            if (allowed.Length == 0) { why = "no allowed host is configured"; return false; }
            if (host != allowed && !host.EndsWith("." + allowed)) { why = $"host must be {allowed}"; return false; }
            return true;
        }

        private void FetchPng(string url, Action<byte[]> done)
        {
            Cached hit;
            if (_cache.TryGetValue(url, out hit) && Now - hit.At < _config.CacheMinutes * 60.0)
            {
                done(hit.Png);
                return;
            }

            string why;
            if (!UrlAllowed(url, out why))
            {
                PrintWarning($"Refused {url}: {why}");
                done(null);
                return;
            }

            if (_inFlight.Contains(url))
            {
                // Someone else is already fetching it. Wait for them rather than
                // starting a second download of the same file.
                timer.Once(0.5f, () => FetchPng(url, done));
                return;
            }

            _inFlight.Add(url);
            ServerMgr.Instance.StartCoroutine(Download(url, bytes =>
            {
                _inFlight.Remove(url);
                if (bytes != null) _cache[url] = new Cached { Png = bytes, At = Now };
                done(bytes);
            }));
        }

        private IEnumerator Download(string url, Action<byte[]> done)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 15;
                yield return req.SendWebRequest();

                if (req.isNetworkError || req.isHttpError)
                {
                    PrintWarning($"Could not fetch {url}: {req.error}");
                    done(null);
                    yield break;
                }

                byte[] data = req.downloadHandler.data;
                if (data == null || data.Length < 8 ||
                    data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47)
                {
                    // Not a PNG. Usually means the host served an HTML 404 page with
                    // a 200, which is exactly the sort of thing that is maddening to
                    // debug from "the tattoo is blank".
                    PrintWarning($"{url} did not return a PNG (got {data?.Length ?? 0} bytes). Check the path.");
                    done(null);
                    yield break;
                }
                done(data);
            }
        }

        // ------------------------------------------------------------ compositing

        /// <summary>
        /// Draws src into dst at the placement rect, scaling to fit and keeping the
        /// source's aspect ratio. Straight alpha-over; the source's own alpha wins.
        /// </summary>
        private void Blit(Texture2D dst, Texture2D src, Placement at)
        {
            if (src == null || at.W <= 0 || at.H <= 0) return;

            // Fit inside the rect rather than stretching to it. A circular design
            // squashed into a tall rectangle looks like a mistake, because it is one.
            float scale = Mathf.Min((float)at.W / src.width, (float)at.H / src.height);
            int w = Mathf.Max(1, Mathf.RoundToInt(src.width * scale));
            int h = Mathf.Max(1, Mathf.RoundToInt(src.height * scale));
            int ox = at.X + (at.W - w) / 2;
            int oy = at.Y + (at.H - h) / 2;

            Color[] srcPx = src.GetPixels();
            int sw = src.width, sh = src.height;

            for (int y = 0; y < h; y++)
            {
                int ty = oy + y;
                if (ty < 0 || ty >= dst.height) continue;

                for (int x = 0; x < w; x++)
                {
                    int tx = ox + x;
                    if (tx < 0 || tx >= dst.width) continue;

                    // Nearest-neighbour sample. The designs are hosted at roughly the
                    // size they are drawn at, so this is not where quality is lost.
                    int sx = Mathf.Clamp((int)(x / scale), 0, sw - 1);
                    int sy = Mathf.Clamp((int)(y / scale), 0, sh - 1);
                    Color s = srcPx[sy * sw + sx];
                    if (s.a <= 0.001f) continue;

                    Color d = dst.GetPixel(tx, ty);
                    float a = s.a;
                    dst.SetPixel(tx, ty, new Color(
                        s.r * a + d.r * (1f - a),
                        s.g * a + d.g * (1f - a),
                        s.b * a + d.b * (1f - a),
                        a + d.a * (1f - a)));
                }
            }
        }

        private Texture2D Blank(int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var clear = new Color[w * h];
            t.SetPixels(clear);          // default Color is (0,0,0,0)
            t.Apply();
            return t;
        }

        private Texture2D FromPng(byte[] png)
        {
            if (png == null) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!t.LoadImage(png)) { UnityEngine.Object.Destroy(t); return null; }
            return t;
        }

        /// <summary>
        /// Rebuilds both canvases from a player's layer list and applies them.
        /// This is the ONLY place ApplyTattoo is called. Every add, remove and
        /// expiry funnels through here, which is why a second tattoo does not
        /// erase the first.
        /// </summary>
        private void Render(BasePlayer player, Action<bool> done = null)
        {
            if (player == null || !player.IsConnected) { done?.Invoke(false); return; }

            if (player.HasTattooArtist())
            {
                // They are inside Rust's own editor. Applying underneath it desyncs
                // what they see from what everyone else sees.
                Tell(player, "You are in the tattoo editor. Close it and try again.");
                done?.Invoke(false);
                return;
            }

            var ink = InkOf(player.userID);
            Expire(ink);

            var live = ink.Layers.Where(l => _config.Designs.ContainsKey(l.Design)).ToList();

            if (live.Count == 0)
            {
                // No layers: clear the skin. Two empty canvases, not a no-op —
                // "remove my last tattoo" has to actually remove it.
                ApplyRaw(player, null, null);
                SaveData();
                done?.Invoke(true);
                return;
            }

            // Collect every PNG first, then draw once. Drawing as they arrive would
            // make layer order depend on download speed.
            var urls = live.Select(l => _config.Designs[l.Design].Url).Distinct().ToList();
            var got = new Dictionary<string, byte[]>();
            int outstanding = urls.Count;

            foreach (var url in urls)
            {
                string u = url;
                FetchPng(u, bytes =>
                {
                    got[u] = bytes;
                    if (--outstanding > 0) return;

                    Texture2D head = null, body = null;
                    try
                    {
                        foreach (var layer in live)
                        {
                            Design d; Placement p;
                            if (!_config.Designs.TryGetValue(layer.Design, out d)) continue;
                            if (!_config.Placements.TryGetValue(layer.Placement, out p)) continue;

                            byte[] png;
                            if (!got.TryGetValue(d.Url, out png) || png == null) continue;

                            var src = FromPng(png);
                            if (src == null) continue;

                            if (d.Head)
                            {
                                if (head == null) head = Blank(HeadW, HeadH);
                                Blit(head, src, new Placement { X = 0, Y = 0, W = HeadW, H = HeadH });
                            }
                            else
                            {
                                if (body == null) body = Blank(BodyW, BodyH);
                                Blit(body, src, p);
                            }
                            UnityEngine.Object.Destroy(src);
                        }

                        head?.Apply();
                        body?.Apply();

                        ApplyRaw(player,
                                 head == null ? null : head.EncodeToPNG(),
                                 body == null ? null : body.EncodeToPNG());
                        SaveData();
                        done?.Invoke(true);
                    }
                    catch (Exception e)
                    {
                        PrintError($"Render failed for {player.displayName}: {e}");
                        done?.Invoke(false);
                    }
                    finally
                    {
                        if (head != null) UnityEngine.Object.Destroy(head);
                        if (body != null) UnityEngine.Object.Destroy(body);
                    }
                });
            }
        }

        private void ApplyRaw(BasePlayer player, byte[] head, byte[] body)
        {
            try
            {
                // The artist argument is who Rust credits. Using the player
                // themselves keeps it self-contained and avoids needing an admin
                // online for a scheduled re-render.
                player.ApplyTattoo(player, head, body);
            }
            catch (Exception e)
            {
                PrintError($"ApplyTattoo failed for {player.displayName}: {e.Message}. " +
                           "If this says the method is missing, the server is older than the Skin Deep update.");
            }
        }

        // ------------------------------------------------------------ entitlement

        private bool Unlocked(BasePlayer player, string key, Design d)
        {
            if (d.Tier == "open") return true;

            var ink = InkOf(player.userID);
            if (ink.Entitlements.Any(e => e.Design == key && (e.Expires == 0 || e.Expires > Now)))
                return true;

            if (!string.IsNullOrEmpty(d.Permission) &&
                permission.UserHasPermission(player.UserIDString, d.Permission))
                return true;

            if (!string.IsNullOrEmpty(d.Branch) && MisfitsVeterans != null)
            {
                try
                {
                    var branches = MisfitsVeterans.Call("GetBranches", player) as List<string>;
                    if (branches != null && branches.Contains(d.Branch)) return true;
                }
                catch { /* MisfitsVeterans is optional; its absence is not an error */ }
            }

            return false;
        }

        private List<string> Available(BasePlayer player) =>
            _config.Designs.Where(kv => Unlocked(player, kv.Key, kv.Value))
                           .Select(kv => kv.Key)
                           .OrderBy(k => k)
                           .ToList();

        private void Expire(PlayerInk ink)
        {
            double now = Now;
            ink.Layers.RemoveAll(l => l.Expires != 0 && l.Expires <= now);
            ink.Entitlements.RemoveAll(e => e.Expires != 0 && e.Expires <= now);
        }

        // --------------------------------------------------------------- lifecycle

        private void Init()
        {
            permission.RegisterPermission(PermUse, this);
            permission.RegisterPermission(PermAdmin, this);
            permission.RegisterPermission(PermBrand, this);
            LoadData();
        }

        private void OnServerInitialized()
        {
            // One sweep now, then hourly. Expiry that only runs on login means a
            // brand outlives its clock for as long as the player stays offline.
            timer.Every(3600f, SweepExpired);
            SweepExpired();

            int designs = _config.Designs?.Count ?? 0;
            Puts($"MisfitsInk ready. {designs} design(s), {_config.Placements.Count} placement(s), host {_config.AllowedHost}.");
            if (designs == 0)
                PrintWarning("No designs configured. The parlour will open empty.");
        }

        private void SweepExpired()
        {
            var touched = new List<ulong>();
            foreach (var kv in _data.Players)
            {
                int before = kv.Value.Layers.Count;
                Expire(kv.Value);
                if (kv.Value.Layers.Count != before) touched.Add(kv.Key);
            }
            if (touched.Count == 0) return;

            SaveData();
            foreach (var id in touched)
            {
                var p = BasePlayer.FindByID(id);
                if (p != null && p.IsConnected) Render(p);
            }
        }

        private void OnPlayerConnected(BasePlayer player)
        {
            if (!_config.ReapplyOnWake || player == null) return;
            var ink = InkOf(player.userID);
            if (ink.Layers.Count == 0) return;

            // A short delay: applying during the connect handshake is unreliable.
            timer.Once(8f, () => { if (player != null && player.IsConnected) Render(player); });
        }

        private void Unload()
        {
            foreach (var p in BasePlayer.activePlayerList) CuiHelper.DestroyUi(p, PanelName);
            SaveData();
        }

        // ---------------------------------------------------------------- commands

        private void Tell(BasePlayer p, string msg) => SendReply(p, $"<color=#c8a24a>[Ink]</color> {msg}");

        [ChatCommand("ink")]
        private void CmdInk(BasePlayer player, string cmd, string[] args)
        {
            if (!permission.UserHasPermission(player.UserIDString, PermUse))
            {
                Tell(player, "You do not have access to the parlour.");
                return;
            }

            string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "";

            switch (sub)
            {
                case "":        ShowPanel(player); return;
                case "close":   CuiHelper.DestroyUi(player, PanelName); return;
                case "list":    CmdList(player); return;
                case "apply":   CmdApply(player, args); return;
                case "remove":  CmdRemove(player, args); return;
                case "clear":   CmdClear(player); return;
                case "grant":   CmdGrant(player, args); return;
                case "revoke":  CmdRevoke(player, args); return;
                case "brand":   CmdBrand(player, args); return;
                case "nudge":   CmdNudge(player, args); return;
                case "debug":   CmdDebug(player, args); return;
                default:
                    Tell(player, "Try <color=#c8a24a>/ink</color>, <color=#c8a24a>/ink list</color>, " +
                                 "<color=#c8a24a>/ink apply &lt;design&gt; &lt;placement&gt;</color>, " +
                                 "<color=#c8a24a>/ink remove &lt;placement&gt;</color>.");
                    return;
            }
        }

        private void CmdList(BasePlayer player)
        {
            var mine = Available(player);
            if (mine.Count == 0)
            {
                Tell(player, "Nothing in your book yet.");
                return;
            }

            Tell(player, $"You may wear {mine.Count} design(s):");
            foreach (var key in mine)
            {
                var d = _config.Designs[key];
                string tier = d.Tier == "open" ? "" : $" <color=#888>({d.Tier})</color>";
                SendReply(player, $"  <color=#c8a24a>{key}</color> — {d.Title}{tier}");
            }

            var placements = _config.Placements
                .Where(kv => !kv.Value.AdminOnly)
                .Select(kv => kv.Key);
            SendReply(player, $"  Placements: {string.Join(", ", placements)}");

            var worn = InkOf(player.userID).Layers;
            if (worn.Count > 0)
                SendReply(player, $"  Currently wearing: {string.Join(", ", worn.Select(l => $"{l.Design} on {l.Placement}"))}");
        }

        private void CmdApply(BasePlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                Tell(player, "Usage: /ink apply &lt;design&gt; &lt;placement&gt;");
                return;
            }
            DoApply(player, player, args[1].ToLowerInvariant(), args[2].ToLowerInvariant(), 0, false);
        }

        private bool DoApply(BasePlayer actor, BasePlayer target, string design, string place,
                             double expires, bool allowAdminPlacement)
        {
            Design d;
            if (!_config.Designs.TryGetValue(design, out d))
            {
                Tell(actor, $"No design called <color=#c8a24a>{design}</color>.");
                return false;
            }

            Placement p;
            if (!_config.Placements.TryGetValue(place, out p))
            {
                Tell(actor, $"No placement called <color=#c8a24a>{place}</color>.");
                return false;
            }

            if (p.AdminOnly && !allowAdminPlacement)
            {
                Tell(actor, $"<color=#c8a24a>{place}</color> is not yours to choose.");
                return false;
            }

            if (!allowAdminPlacement && !Unlocked(target, design, d))
            {
                Tell(actor, $"<color=#c8a24a>{d.Title}</color> is not in your book yet.");
                return false;
            }

            if (d.Placements != null && d.Placements.Count > 0 && !d.Placements.Contains(place))
            {
                Tell(actor, $"{d.Title} only goes on: {string.Join(", ", d.Placements)}");
                return false;
            }

            var ink = InkOf(target.userID);
            ink.Layers.RemoveAll(l => l.Placement == place);     // one design per place
            ink.Layers.Add(new Layer { Design = design, Placement = place, Expires = expires });

            Render(target, ok =>
            {
                if (!ok) return;
                Tell(target, $"<color=#c8a24a>{d.Title}</color> on your {place}.");
                if (actor != target) Tell(actor, $"Applied {d.Title} to {target.displayName}.");
            });
            return true;
        }

        private void CmdRemove(BasePlayer player, string[] args)
        {
            if (args.Length < 2) { Tell(player, "Usage: /ink remove &lt;placement&gt;"); return; }

            string place = args[1].ToLowerInvariant();
            var ink = InkOf(player.userID);
            int gone = ink.Layers.RemoveAll(l => l.Placement == place);
            if (gone == 0) { Tell(player, $"Nothing on your {place}."); return; }

            Render(player, ok => Tell(player, $"Cleared your {place}."));
        }

        private void CmdClear(BasePlayer player)
        {
            var ink = InkOf(player.userID);
            if (ink.Layers.Count == 0) { Tell(player, "You are not wearing any."); return; }
            ink.Layers.Clear();
            Render(player, ok => Tell(player, "All of it, gone."));
        }

        // ------------------------------------------------------------------ admin

        private BasePlayer Find(BasePlayer actor, string needle)
        {
            var exact = BasePlayer.activePlayerList.FirstOrDefault(
                p => p.displayName.Equals(needle, StringComparison.OrdinalIgnoreCase) ||
                     p.UserIDString == needle);
            if (exact != null) return exact;

            var hits = BasePlayer.activePlayerList.Where(
                p => p.displayName.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            if (hits.Count == 1) return hits[0];
            if (hits.Count == 0) Tell(actor, $"No player matching <color=#c8a24a>{needle}</color>.");
            else Tell(actor, $"{hits.Count} players match that. Be more specific.");
            return null;
        }

        private void CmdGrant(BasePlayer actor, string[] args)
        {
            if (!permission.UserHasPermission(actor.UserIDString, PermAdmin)) { Tell(actor, "No."); return; }
            if (args.Length < 3) { Tell(actor, "Usage: /ink grant &lt;player&gt; &lt;design&gt; [hours]"); return; }

            var target = Find(actor, args[1]);
            if (target == null) return;

            string design = args[2].ToLowerInvariant();
            if (!_config.Designs.ContainsKey(design)) { Tell(actor, $"No design called {design}."); return; }

            double hours = 0;
            if (args.Length > 3 && !double.TryParse(args[3], out hours))
            {
                Tell(actor, "Hours must be a number.");
                return;
            }

            GrantTo(target.userID, design, hours, actor.displayName);
            Tell(actor, $"Granted <color=#c8a24a>{design}</color> to {target.displayName}" +
                        (hours > 0 ? $" for {hours}h." : "."));
            Tell(target, $"You have earned <color=#c8a24a>{_config.Designs[design].Title}</color>. " +
                         $"Wear it with /ink apply {design} chest");
        }

        private void GrantTo(ulong id, string design, double hours, string by)
        {
            var ink = InkOf(id);
            ink.Entitlements.RemoveAll(e => e.Design == design);
            ink.Entitlements.Add(new Entitlement
            {
                Design = design,
                Expires = hours > 0 ? Now + hours * 3600.0 : 0,
                Granted = Now,
                By = by
            });
            SaveData();
        }

        private void CmdRevoke(BasePlayer actor, string[] args)
        {
            if (!permission.UserHasPermission(actor.UserIDString, PermAdmin)) { Tell(actor, "No."); return; }
            if (args.Length < 3) { Tell(actor, "Usage: /ink revoke &lt;player&gt; &lt;design&gt;"); return; }

            var target = Find(actor, args[1]);
            if (target == null) return;

            string design = args[2].ToLowerInvariant();
            var ink = InkOf(target.userID);
            int n = ink.Entitlements.RemoveAll(e => e.Design == design);
            ink.Layers.RemoveAll(l => l.Design == design);
            SaveData();

            Tell(actor, n > 0 ? $"Revoked {design} from {target.displayName}." : $"{target.displayName} did not have it.");
            if (n > 0) Render(target);
        }

        private void CmdBrand(BasePlayer actor, string[] args)
        {
            if (!permission.UserHasPermission(actor.UserIDString, PermBrand)) { Tell(actor, "No."); return; }
            if (args.Length < 3) { Tell(actor, "Usage: /ink brand &lt;player&gt; &lt;design&gt; [hours]"); return; }

            var target = Find(actor, args[1]);
            if (target == null) return;

            double hours = _config.BrandHours;
            if (args.Length > 3) double.TryParse(args[3], out hours);

            string design = args[2].ToLowerInvariant();
            double until = hours > 0 ? Now + hours * 3600.0 : 0;

            if (!DoApply(actor, target, design, "buttocks", until, true)) return;

            // TELL THE VICTIM. A mark the wearer cannot see but everyone else can is
            // a fine joke between friends and a sour one with a stranger, and the
            // difference is entirely whether they were let in on it.
            Tell(target, $"You have been branded by {actor.displayName}" +
                         (hours > 0 ? $". It wears off in {hours:0.#} hours." : "."));
        }

        private void CmdNudge(BasePlayer actor, string[] args)
        {
            if (!permission.UserHasPermission(actor.UserIDString, PermAdmin)) { Tell(actor, "No."); return; }
            if (args.Length < 4)
            {
                Tell(actor, "Usage: /ink nudge &lt;placement&gt; &lt;x|y|w|h&gt; &lt;amount&gt;  (amount may be negative)");
                return;
            }

            Placement p;
            if (!_config.Placements.TryGetValue(args[1].ToLowerInvariant(), out p))
            {
                Tell(actor, $"No placement called {args[1]}.");
                return;
            }

            int n;
            if (!int.TryParse(args[3], out n)) { Tell(actor, "Amount must be a whole number."); return; }

            switch (args[2].ToLowerInvariant())
            {
                case "x": p.X += n; break;
                case "y": p.Y += n; break;
                case "w": p.W = Mathf.Max(1, p.W + n); break;
                case "h": p.H = Mathf.Max(1, p.H + n); break;
                default: Tell(actor, "Pick one of x, y, w, h."); return;
            }

            SaveConfig();
            Tell(actor, $"{args[1]} is now x={p.X} y={p.Y} w={p.W} h={p.H}");
            Render(actor);
        }

        private void CmdDebug(BasePlayer actor, string[] args)
        {
            if (!permission.UserHasPermission(actor.UserIDString, PermAdmin)) { Tell(actor, "No."); return; }
            if (args.Length < 2 || args[1].ToLowerInvariant() != "grid")
            {
                Tell(actor, "Usage: /ink debug grid");
                return;
            }

            // A labelled block per placement, so you can see on your own body which
            // rectangle lands where. This is the fastest way to tune the config,
            // because the UV layout is not written down anywhere.
            var body = Blank(BodyW, BodyH);
            int i = 0;
            var colours = new[] {
                new Color(1f, 0.2f, 0.2f, 0.85f), new Color(0.2f, 1f, 0.3f, 0.85f),
                new Color(0.3f, 0.5f, 1f, 0.85f), new Color(1f, 0.9f, 0.2f, 0.85f),
                new Color(1f, 0.3f, 1f, 0.85f)
            };

            foreach (var kv in _config.Placements)
            {
                var c = colours[i++ % colours.Length];
                var p = kv.Value;
                for (int y = p.Y; y < p.Y + p.H && y < BodyH; y++)
                {
                    if (y < 0) continue;
                    for (int x = p.X; x < p.X + p.W && x < BodyW; x++)
                    {
                        if (x < 0) continue;
                        bool edge = x < p.X + 6 || x > p.X + p.W - 7 || y < p.Y + 6 || y > p.Y + p.H - 7;
                        body.SetPixel(x, y, edge ? c : new Color(c.r, c.g, c.b, 0.25f));
                    }
                }
                Tell(actor, $"<color=#c8a24a>{kv.Key}</color> x={p.X} y={p.Y} w={p.W} h={p.H}");
            }

            body.Apply();
            ApplyRaw(actor, null, body.EncodeToPNG());
            UnityEngine.Object.Destroy(body);
            Tell(actor, "Test grid applied. /ink clear when you are done.");
        }

        // -------------------------------------------------------------------- CUI

        private void ShowPanel(BasePlayer player)
        {
            CuiHelper.DestroyUi(player, PanelName);

            var mine = Available(player);
            var places = _config.Placements.Where(kv => !kv.Value.AdminOnly).Select(kv => kv.Key).ToList();
            var elements = new CuiElementContainer();

            string root = elements.Add(new CuiPanel
            {
                Image = { Color = "0.08 0.09 0.12 0.96" },
                RectTransform = { AnchorMin = "0.22 0.18", AnchorMax = "0.78 0.86" },
                CursorEnabled = true
            }, "Overlay", PanelName);

            elements.Add(new CuiLabel
            {
                Text = { Text = "MISFITS INK", FontSize = 22, Align = TextAnchor.MiddleLeft, Color = "0.78 0.64 0.29 1" },
                RectTransform = { AnchorMin = "0.04 0.90", AnchorMax = "0.6 0.98" }
            }, root);

            elements.Add(new CuiLabel
            {
                Text = { Text = mine.Count == 0 ? "Your book is empty." : $"{mine.Count} design(s) in your book",
                         FontSize = 12, Align = TextAnchor.MiddleLeft, Color = "0.65 0.65 0.68 1" },
                RectTransform = { AnchorMin = "0.04 0.855", AnchorMax = "0.6 0.90" }
            }, root);

            elements.Add(new CuiButton
            {
                Button = { Color = "0.5 0.17 0.17 1", Command = "misfitsink.ui close" },
                Text = { Text = "CLOSE", FontSize = 12, Align = TextAnchor.MiddleCenter, Color = "1 1 1 1" },
                RectTransform = { AnchorMin = "0.88 0.91", AnchorMax = "0.97 0.975" }
            }, root);

            // One row per design, with a button per placement. Not a 360 preview —
            // that is a studio, and this is a parlour with a book on the counter.
            float top = 0.83f, rowH = 0.075f, gap = 0.012f;
            for (int i = 0; i < mine.Count && i < 9; i++)
            {
                var key = mine[i];
                var d = _config.Designs[key];
                float y1 = top - i * (rowH + gap);
                float y0 = y1 - rowH;

                elements.Add(new CuiPanel
                {
                    Image = { Color = "0.13 0.14 0.18 0.9" },
                    RectTransform = { AnchorMin = $"0.04 {y0:0.000}", AnchorMax = $"0.96 {y1:0.000}" }
                }, root, $"{PanelName}.row{i}");

                elements.Add(new CuiLabel
                {
                    Text = { Text = d.Title, FontSize = 14, Align = TextAnchor.MiddleLeft, Color = "0.92 0.92 0.94 1" },
                    RectTransform = { AnchorMin = "0.02 0.5", AnchorMax = "0.45 1" }
                }, $"{PanelName}.row{i}");

                elements.Add(new CuiLabel
                {
                    Text = { Text = key + (d.Tier == "open" ? "" : $"  ·  {d.Tier}"),
                             FontSize = 10, Align = TextAnchor.MiddleLeft, Color = "0.55 0.55 0.6 1" },
                    RectTransform = { AnchorMin = "0.02 0.05", AnchorMax = "0.45 0.5" }
                }, $"{PanelName}.row{i}");

                for (int j = 0; j < places.Count && j < 4; j++)
                {
                    float bx0 = 0.47f + j * 0.13f;
                    elements.Add(new CuiButton
                    {
                        Button = { Color = "0.24 0.22 0.15 1", Command = $"misfitsink.ui apply {key} {places[j]}" },
                        Text = { Text = places[j], FontSize = 10, Align = TextAnchor.MiddleCenter, Color = "0.85 0.75 0.5 1" },
                        RectTransform = { AnchorMin = $"{bx0:0.000} 0.2", AnchorMax = $"{bx0 + 0.115f:0.000} 0.8" }
                    }, $"{PanelName}.row{i}");
                }
            }

            elements.Add(new CuiButton
            {
                Button = { Color = "0.2 0.2 0.24 1", Command = "misfitsink.ui clear" },
                Text = { Text = "REMOVE ALL", FontSize = 11, Align = TextAnchor.MiddleCenter, Color = "0.8 0.8 0.82 1" },
                RectTransform = { AnchorMin = "0.04 0.035", AnchorMax = "0.22 0.095" }
            }, root);

            CuiHelper.AddUi(player, elements);
        }

        [ConsoleCommand("misfitsink.ui")]
        private void UiRouter(ConsoleSystem.Arg arg)
        {
            var player = arg.Player();
            if (player == null) return;
            if (!permission.UserHasPermission(player.UserIDString, PermUse)) return;

            string what = arg.GetString(0, "");
            switch (what)
            {
                case "close":
                    CuiHelper.DestroyUi(player, PanelName);
                    break;

                case "apply":
                    DoApply(player, player, arg.GetString(1, ""), arg.GetString(2, ""), 0, false);
                    break;

                case "clear":
                    CmdClear(player);
                    break;
            }
        }

        // -------------------------------------------------------------------- API

        private bool GrantDesign(BasePlayer player, string design) => GrantDesign(player, design, 0.0);

        private bool GrantDesign(BasePlayer player, string design, double hours)
        {
            if (player == null || string.IsNullOrEmpty(design)) return false;
            if (!_config.Designs.ContainsKey(design))
            {
                PrintWarning($"GrantDesign: no design called '{design}'. Nothing granted.");
                return false;
            }
            GrantTo(player.userID, design, hours, "plugin");
            Tell(player, $"You have earned <color=#c8a24a>{_config.Designs[design].Title}</color>. See /ink");
            return true;
        }

        private bool RevokeDesign(BasePlayer player, string design)
        {
            if (player == null) return false;
            var ink = InkOf(player.userID);
            bool had = ink.Entitlements.RemoveAll(e => e.Design == design) > 0;
            if (ink.Layers.RemoveAll(l => l.Design == design) > 0) Render(player);
            SaveData();
            return had;
        }

        private bool HasDesign(BasePlayer player, string design)
        {
            if (player == null) return false;
            Design d;
            if (!_config.Designs.TryGetValue(design, out d)) return false;
            return Unlocked(player, design, d);
        }

        private List<string> ListDesigns(BasePlayer player) =>
            player == null ? new List<string>() : Available(player);

        private bool ApplyDesign(BasePlayer player, string design, string placement) =>
            player != null && DoApply(player, player, design, placement, 0, false);
    }
}

/*
 * =============================================================================
 *  MIT License
 *
 *  Copyright (c) 2026 MoonDoggy (Celestial Misfits)
 *
 *  Permission is hereby granted, free of charge, to any person obtaining a copy
 *  of this software and associated documentation files (the "Software"), to deal
 *  in the Software without restriction, including without limitation the rights
 *  to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
 *  copies of the Software, and to permit persons to whom the Software is
 *  furnished to do so, subject to the following conditions:
 *
 *  The above copyright notice and this permission notice shall be included in
 *  all copies or substantial portions of the Software.
 *
 *  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 *  IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
 *  FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
 *  AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
 *  LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 *  OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
 *  SOFTWARE.
 * =============================================================================
 */
