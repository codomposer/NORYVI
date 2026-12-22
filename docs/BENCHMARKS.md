# Benchmarks

These results were measured on 2026-12-22. You can repeat them on your own PC with [`tools/bench/bench.ps1`](../tools/bench/bench.ps1).

**Method.** Each browser starts with a fresh, throwaway profile in a 1280×800 window. The script waits until the page has loaded, lets it settle for 10 seconds, and then averages 3 samples of the **total private working set of every process the browser started**. Private working set is the figure Task Manager shows in its "Memory" column. Every run is screenshotted so that rendering can be checked.

**Test machine.** Intel Core Ultra 7 265K with Intel integrated graphics, 32 GB RAM, Windows 11, WebView2 and Edge 159, Chrome stable, and a Servo nightly from 2026-12-22.

## One page at a time (MB)

| Engine / setup | Wikipedia | Hacker News | GitHub | BBC | YouTube | **Average** |
|---|---|---|---|---|---|---|
| Chrome | 326 | 227 | 353 | 260 | 491 | **331** |
| Edge | 266 | 219 | 413 | 245 | 388 | **306** |
| Servo (nightly) | 216 | 141 | 281 | 325 | 406 | **274** |
| WebView2 with no tuning | 177 | 112 | 254 | 277 | 441 | **252** |
| NORYVI eco flags + GPU on | 162 | 103 | 229 | 250 | 403 | **229** |
| **NORYVI default** | 113 | 69 | 161 | 193 | 301 | **167** |
| NORYVI + V8 lite mode | 110 | 66 | 158 | 172 | 229 | **147** |
| NORYVI + site isolation off | 113 | 66 | 167 | 93 | 297 | **147** |

## Five tabs open (MB)

Chrome and Edge loaded all five pages at once. NORYVI opened each tab for 8 seconds (`--visit-all=8`), as a person reading them would, and finished on YouTube.

| Browser | After 50 s | After 90 s |
|---|---|---|
| Chrome | 597 | 542 |
| Edge | 563 | 520 |
| **NORYVI (Strong saver, the default)** | 433 | **295** |
| NORYVI (Balanced saver) | 470 | 249 |
| NORYVI (Extreme saver) | 228 | **184** |

## Findings

- **NORYVI's defaults use about half of Chrome's memory on a single page**, and less again when several tabs are open, because background tabs sleep and then unload.
- **Software rendering (`--disable-gpu`) is the single biggest saving** after tab sleeping. It removes 50–120 MB of GPU-process memory.
- **Servo used more memory than NORYVI on every page in this test.** It runs every tab in a single process, and it left parts of Wikipedia, GitHub and YouTube unrendered. It is not yet a lower-memory choice for NORYVI, although it is worth testing again as it matures.
- **V8 lite mode saves about 12% on average, and 24% on YouTube.** It turns off V8's optimizing compiler, so JavaScript-heavy sites run more slowly. It is not enabled by default.
- **Turning off site isolation saved 52% on BBC**, which embeds content from many other sites, but made little difference elsewhere. It weakens protection between sites, so NORYVI does not use it by default.

## Caveats

- These are single runs on one machine. Two results that looked wrong were re-run twice: one turned out to be a fluke and was replaced, and the other was confirmed.
- Websites change from day to day. Expect variation of about ±10%.
- Ladybird has no Windows build and Firefox was not installed, so neither was tested.
- Chrome's page area can appear grey in the screenshots because PrintWindow cannot capture its GPU-drawn content. The pages still loaded, as their tab titles show.
