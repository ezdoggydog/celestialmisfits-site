/*
 * =============================================================================
 *  MisfitsVeterans  v1.0.0  —  by MoonDoggy  (Carbon)
 *  Celestial Misfits. Handcrafted by MoonDoggy and Claude.
 *  Questions? Contact MoonDoggy on Discord: zzmoondoggy
 *
 *  MIT. The licence text is at the bottom of this file, so it travels with it.
 * =============================================================================
 *
 *  WHAT IT DOES
 *  ----------------------------------------------------------------------------
 *  Registers the veteran permissions and nothing else. It grants nothing on its
 *  own and it decides nothing. Other plugins ask it who is a veteran.
 *
 *      misfits.veteran               any branch -- for things that do not care
 *      misfits.veteran.usmc          Marine Corps
 *      misfits.veteran.army          Army
 *      misfits.veteran.navy          Navy
 *      misfits.veteran.airforce      Air Force
 *      misfits.veteran.spaceforce    Space Force
 *      misfits.veteran.coastguard    Coast Guard
 *      misfits.veteran.sof           Special Operations Forces -- a QUALIFIER, not a branch
 *
 *  WHY THIS IS ITS OWN PLUGIN
 *  ----------------------------------------------------------------------------
 *  Carbon will not grant a permission no plugin has registered, so something has
 *  to own these. It could have been the tattoo plugin, but these grants are
 *  MANUAL -- there is no way to verify service in game, so MoonDoggy grants each
 *  one by hand. That makes them the most expensive permissions on the server to
 *  re-create, and binding them to one feature would mean re-granting every holder
 *  the day that feature is rewritten.
 *
 *  So the namespace is `misfits.`, not `misfitsink.`: a veteran is a fact about a
 *  person, not a feature of a plugin. Tattoos are the first thing to read it.
 *  A title, a channel, a Veterans Day event or a kit could be next, and none of
 *  them should need a permission of their own.
 *
 *  SOF IS A QUALIFIER, NOT A BRANCH
 *  ----------------------------------------------------------------------------
 *  SOF cuts ACROSS the six rather than sitting beside them: a Marine Raider holds
 *  `usmc` AND `sof`, a Green Beret holds `army` AND `sof`. So it lives in its own
 *  set, and the rule that drops the parent permission when the last branch goes
 *  has to count qualifiers too -- otherwise revoking someone's branch would strip
 *  `misfits.veteran` from a man who is still marked SOF.
 *
 *  WHY "spaceforce" AND NOT "sf"
 *  ----------------------------------------------------------------------------
 *  **SF means Special Forces to most veterans.** Space Force is USSF. Abbreviating
 *  it would confuse exactly the people these are for, so every branch is spelled
 *  out and there are no abbreviations to guess at.
 *
 *  THE PARENT PERMISSION IS AUTOMATIC
 *  ----------------------------------------------------------------------------
 *  Granting any branch grants `misfits.veteran` too, and revoking the last branch
 *  takes it away again. Nobody should have to remember to grant two things, and a
 *  server where half the veterans are missing the parent permission is a bug that
 *  shows up months later in whatever reads it.
 *
 *  COMMANDS (console or RCON)
 *  ----------------------------------------------------------------------------
 *    misfitsveterans.grant  <name|steamid> <branch>   grant, parent included
 *    misfitsveterans.revoke <name|steamid> <branch>   revoke; "all" for every one
 *    misfitsveterans.list   [branch]                  who holds what
 *    misfitsveterans.branches                         the branch names
 *
 *  FOR OTHER PLUGINS
 *  ----------------------------------------------------------------------------
 *    MisfitsVeterans.Call("IsVeteran", player)        -> bool
 *    MisfitsVeterans.Call("GetBranches", player)      -> List<string>
 *    MisfitsVeterans.Call("GetBranchNames", player)   -> List<string>  (display)
 *
 * =============================================================================
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Oxide.Core;
using Oxide.Core.Libraries.Covalence;

namespace Oxide.Plugins
{
    [Info("MisfitsVeterans", "MoonDoggy", "1.1.0")]
    [Description("Registers the veteran permissions. Grants nothing, decides nothing; other plugins read it.")]
    public class MisfitsVeterans : CovalencePlugin
    {
        private const string PermAny = "misfits.veteran";

        // key -> display name. The key is the permission suffix and the thing typed
        // at the console; the display name is what a player should ever see.
        private static readonly Dictionary<string, string> Branches = new Dictionary<string, string>
        {
            { "usmc",       "Marine Corps" },
            { "army",       "Army" },
            { "navy",       "Navy" },
            { "airforce",   "Air Force" },
            { "spaceforce", "Space Force" },
            { "coastguard", "Coast Guard" },
        };

        // Not branches. These cut across the six, so grant/revoke accept them and the
        // parent permission survives while ANY branch or qualifier is held.
        private static readonly Dictionary<string, string> Qualifiers = new Dictionary<string, string>
        {
            { "sof", "Special Operations Forces" },
        };

        private static bool IsKnown(string key) => Branches.ContainsKey(key) || Qualifiers.ContainsKey(key);
        private static string Label(string key) => Branches.ContainsKey(key) ? Branches[key] : Qualifiers[key];
        private static IEnumerable<string> AllKeys => Branches.Keys.Concat(Qualifiers.Keys);

        private static string Perm(string branch) => PermAny + "." + branch;

        #region Lifecycle

        private void Init()
        {
            permission.RegisterPermission(PermAny, this);
            foreach (var k in AllKeys) permission.RegisterPermission(Perm(k), this);
            Puts($"Registered {Branches.Count + Qualifiers.Count + 1} veteran permissions.");
        }

        private void OnServerInitialized()
        {
            // A holder of a branch who is missing the parent is invisible to anything that
            // checks only `misfits.veteran`. Cheap to repair on load, and it means a grant
            // made by hand with `c.grant` rather than through this plugin still works.
            int fixedUp = 0;
            foreach (var b in AllKeys)
            {
                foreach (var raw in permission.GetPermissionUsers(Perm(b)))
                {
                    string id = StripTag(raw);
                    if (string.IsNullOrEmpty(id)) continue;
                    if (!permission.UserHasPermission(id, PermAny))
                    {
                        permission.GrantUserPermission(id, PermAny, this);
                        fixedUp++;
                    }
                }
            }
            if (fixedUp > 0) Puts($"Added the parent permission to {fixedUp} veteran(s) who were missing it.");
        }

        // GetPermissionUsers returns entries like "76561198000000000(Name)".
        private static string StripTag(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            int i = s.IndexOf('(');
            return i < 0 ? s : s.Substring(0, i);
        }

        #endregion

        #region API for other plugins

        private bool IsVeteran(BasePlayer player) =>
            player != null && permission.UserHasPermission(player.UserIDString, PermAny);

        private List<string> GetBranches(BasePlayer player)
        {
            var list = new List<string>();
            if (player == null) return list;
            foreach (var b in AllKeys)
                if (permission.UserHasPermission(player.UserIDString, Perm(b))) list.Add(b);
            return list;
        }

        private List<string> GetBranchNames(BasePlayer player) =>
            GetBranches(player).Select(Label).ToList();

        #endregion

        #region Console commands

        private IPlayer Resolve(string who)
        {
            var p = players.FindPlayer(who);
            if (p != null) return p;
            // Allow granting to someone who has never joined, by bare steamid.
            ulong id;
            return ulong.TryParse(who, out id) ? null : null;
        }

        [Command("misfitsveterans.grant"), Permission("misfits.veteran.admin")]
        private void CmdGrant(IPlayer caller, string cmd, string[] args)
        {
            if (args.Length < 2) { caller.Reply("misfitsveterans.grant <name|steamid> <branch>"); return; }
            string branch = args[1].ToLowerInvariant();
            if (!IsKnown(branch))
            {
                caller.Reply($"Unknown '{branch}'. Branches: {string.Join(", ", Branches.Keys)}. Qualifiers: {string.Join(", ", Qualifiers.Keys)}");
                return;
            }
            string id = IdFor(caller, args[0]);
            if (id == null) return;

            permission.GrantUserPermission(id, Perm(branch), this);
            permission.GrantUserPermission(id, PermAny, this);   // never make anyone remember this
            caller.Reply($"{id}: granted {Label(branch)} ({Perm(branch)}) and {PermAny}.");
        }

        [Command("misfitsveterans.revoke"), Permission("misfits.veteran.admin")]
        private void CmdRevoke(IPlayer caller, string cmd, string[] args)
        {
            if (args.Length < 2) { caller.Reply("misfitsveterans.revoke <name|steamid> <branch|all>"); return; }
            string branch = args[1].ToLowerInvariant();
            string id = IdFor(caller, args[0]);
            if (id == null) return;

            if (branch == "all")
            {
                foreach (var b in AllKeys) permission.RevokeUserPermission(id, Perm(b));
                permission.RevokeUserPermission(id, PermAny);
                caller.Reply($"{id}: revoked every branch and qualifier, and {PermAny}.");
                return;
            }
            if (!IsKnown(branch))
            {
                caller.Reply($"Unknown '{branch}'. Branches: {string.Join(", ", Branches.Keys)}. " +
                             $"Qualifiers: {string.Join(", ", Qualifiers.Keys)}. Or: all");
                return;
            }
            permission.RevokeUserPermission(id, Perm(branch));
            // Drop the parent only once NOTHING is left. QUALIFIERS COUNT: checking branches
            // alone would strip misfits.veteran from a man who is still marked SOF.
            bool anyLeft = AllKeys.Any(b => permission.UserHasPermission(id, Perm(b)));
            if (!anyLeft) permission.RevokeUserPermission(id, PermAny);
            caller.Reply($"{id}: revoked {Label(branch)}." + (anyLeft ? "" : $" Nothing left, so {PermAny} removed too."));
        }

        [Command("misfitsveterans.list"), Permission("misfits.veteran.admin")]
        private void CmdList(IPlayer caller, string cmd, string[] args)
        {
            var only = args.Length > 0 ? args[0].ToLowerInvariant() : null;
            var sb = new System.Text.StringBuilder("Veterans:\n");
            int total = 0;
            foreach (var kv in Branches.Concat(Qualifiers))
            {
                if (only != null && only != kv.Key) continue;
                var users = permission.GetPermissionUsers(Perm(kv.Key));
                total += users.Length;
                sb.Append($"  {kv.Value} ({users.Length})\n");
                foreach (var u in users) sb.Append($"      {u}\n");
            }
            sb.Append($"  -- {total} grant(s); {permission.GetPermissionUsers(PermAny).Length} hold {PermAny}");
            caller.Reply(sb.ToString());
        }

        [Command("misfitsveterans.branches"), Permission("misfits.veteran.admin")]
        private void CmdBranches(IPlayer caller, string cmd, string[] args) =>
            caller.Reply("Branches: " + string.Join(", ", Branches.Select(k => $"{k.Key} = {k.Value}"))
                       + "   Qualifiers: " + string.Join(", ", Qualifiers.Select(k => $"{k.Key} = {k.Value}")));

        private string IdFor(IPlayer caller, string who)
        {
            ulong parsed;
            if (ulong.TryParse(who, out parsed) && who.Length == 17) return who;   // a steamid, joined or not
            var p = players.FindPlayer(who);
            if (p != null) return p.Id;
            caller.Reply($"No player matched '{who}'. Use a full 17-digit steamid for someone who has never joined.");
            return null;
        }

        #endregion
    }
}

/*
 * MIT License
 *
 * Copyright (c) 2026 MoonDoggy (Celestial Misfits)
 *
 * Permission is hereby granted, free of charge, to any person obtaining a copy
 * of this software and associated documentation files (the "Software"), to deal
 * in the Software without restriction, including without limitation the rights
 * to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
 * copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in all
 * copies or substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 * IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
 * FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
 * AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
 * LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 * OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
 * SOFTWARE.
 */
