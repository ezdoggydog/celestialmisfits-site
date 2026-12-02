# Celestial Misfits website

The website for the Celestial Misfits Rust server: plain HTML pages and images, hosted with GitHub Pages.

- `index.html`: home (season banner, seasons calendar, arsenal, donate)
- `guide.html`: player guide (every player command)
- `help.html`: You're not alone (crisis lines, 214 Life, Jump S.T.A.R.T.)
- `img/`: banners and logo

Questions? Contact MoonDoggy on Discord: zzmoondoggy

## The 3D map page

Two files, and the split is the whole trick:

| | |
|---|---|
| `map/misfits-3d.html` | the RustBuild export, **byte-for-byte as generated, never edited** |
| `map.html` | our page: site header and nav, a line of copy, and the export in an iframe |

**Regenerating after a wipe replaces one file and touches nothing else:** export from RustBuild,
overwrite `map/misfits-3d.html`, commit. Nothing in `map.html` mentions the map name or the
monument count, so it does not go stale.

That is why the export is not styled to match the site. Branding it, or injecting our nav into
it, would have to be redone on every single wipe. The iframe gets us the nav *and* a one-file
refresh, where a bare link to the raw export would have stranded visitors on a page with no way
back into the site.

### Generating it

RustBuild is bmgjet's standalone map editor (`https://bmgjet.com/rustbuild/`) -- the same author
as several plugins we run. It reads the game's own files, so the export matches the installed
Rust version. **File ▸ Export ▸ Web View (3D HTML)** for the whole map. There is no separate
"update" command; re-running the export is the update.

Other export modes worth remembering: Web View of **Selection**, of **Player Bases**, and of
**Demo**. Single monuments or custom prefabs export as walkable pages of about **1-6 MB** -- a
fraction of the full map -- which is the cheap way to put, say, a Grimwood build on its own page
without a 17 MB download. RustBuild also emits an embed code, which is effectively what the
iframe in `map.html` is doing by hand.

**It must be regenerated on every map change or wipe.** MoonDoggy, Dec 2 2026: *"It will require
regen with each map/change or map wipe."* Until it is, the page shows the previous map, which is
worse than showing nothing -- a player can plan a run against terrain that no longer exists. The
title carries the map name (`Misfits-12-01-4250`), so the page states which map it is; check that
first if anything looks wrong.

### What is in it

| | |
|---|---|
| size | 17.6 MB, 13.5 MB gzipped (it is mostly base64 of already-compressed data, so it does not shrink much) |
| externals | `cdn.jsdelivr.net` only -- three.js 0.160.0 and three-mesh-bvh 0.7.6, both pinned |
| payloads | 9.3 MB textures, 5.6 MB geometry, 2.5 MB heightmap, inline in `<script type="text/plain">` |
| secrets | none. Checked: no IPs, no connection strings, no keys. (Case-mangled "rcon"/"token" substrings do turn up inside the base64 -- they are coincidence, not content.) |

Check it again on any future export rather than assuming: a map export is a dump of whatever the
editor had loaded, and it is the kind of file that could quietly carry more than terrain.

It is heavy for a phone. That is the trade for not hosting assets separately, and it is worth it.

### Repo growth, the one real cost

Each export is ~17.6 MB and git keeps every version, so the repo grows by that much per wipe --
`.git` was 59 MB before the first one. Monthly wipes add roughly 200 MB a year. Nothing breaks
(GitHub's file limit is 100 MB and Pages' site limit is 1 GB), but it is not free. Always
overwrite the same `map.html` rather than adding dated copies, and if it ever gets unwieldy the
fix is rewriting history for that one path.

### One layout trap, already paid for

`.stage` is `display: grid`, not plain flex. As a flex item it had no *definite* height for the
iframe's `height: 100%` to resolve against, so the iframe silently fell back to its default
150 px inside a 712 px box. Measured, not eyeballed. Desktop comes out 711 px, iPhone 13 464 px,
no horizontal scroll.
