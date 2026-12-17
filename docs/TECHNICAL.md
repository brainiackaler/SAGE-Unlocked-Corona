# How it works

## Single-player auto repair (custom extension 1.3)

Repair is enabled when the INI or its `autorepair` key is absent; an explicit
`autorepair=0` disables the module and its hotkey. Invalid explicit values also
disable it. Configuration is read once at startup.

`corona/AutoRepair.cs` chains the camera update trampoline after the existing
startup zoom hook, or preserves the original prologue when autozoom is disabled.
Only our own recorded trampoline can be chained; unexpected live patches disable
this extension. Game, network, player-list and message-stream globals, message
constructors, repair-module getter and repair-state query are matched against the
game image and cross-checked for RA3 1.12/1.13. No map data is changed.

The native fast path rejects a real network object, replay playback and inactive
worlds before traversing anything. A running external BattleNet client is never
used as a mode signal. The world hash table is read on the game's own update
thread, with ownership checked against the current local player. Selectable
STRUCTURE objects with a live Body and a self-repair module are considered. The
engine's self-repair query checks both the module state and composite structures;
`UNDERGOING_REPAIR` alone is insufficient for paid building self-repair.

The last check before queuing a command verifies that the hotkey is still
enabled, that the world and local player are unchanged, and that the game
has neither entered a network match nor started replay playback. A change
abandons the batch and discards the old cursor. On startup, the signature
matcher parses each pattern once and skips candidates using its first
literal byte. Ambiguous or missing signatures disable the affected extension.

Damage starts a normal `MSG_START_SELF_REPAIR` message (`0x228`) and appends its
object ID through the engine's normal message API. The engine decides eligibility,
cost and healing. The extension never writes health or money. Per-batch limits
cover 2048 objects, 2048 buckets and 32 commands. Large worlds continue next logic
tick using a bucket index and object ID, resolving the ID again instead of retaining
world pointers. Completing a sweep starts an eight-logic-tick rest. Native QPC
counters measure the slow path; there is no managed callback or file I/O per frame.
Registers, EFLAGS, x87 and SIMD state are preserved around native calls.

`RepairControl.cs` uses a blocking Windows message loop and a 200 ms focus timer.
Ctrl+Alt+R is registered with MOD_NOREPEAT only while the game is foreground. A
temporary nonactivating, mouse-transparent window shows state changes. Toggling
off prevents new commands; existing repairs remain under game control.

Notes for anyone who wants to build on this. Addresses are for the current Steam `RA3_1.13.game` (EA's 2025 rebuild, PE timestamp `0x67B7A95B`). Everything gets found by byte pattern so small updates might still work, run it with `--check` to see.

## Basics

- Render rate is at `0xCB8514` (int, 30 by default), logic rate at `0xCB8510` (int, 15). Logic and render are already separate in this build, 2 render frames per logic tick at stock
- Game speed comes from the logic rate. Only change the render side and speed stays normal
- Changing the logic rate does speed the game up. I tried it, don't bother

## Why nothing on disk changes

Launchers that check the game files reject a patched exe, so instead the launcher:

1. starts the stock game with `CREATE_SUSPENDED` and the same `-config "<SkuDef>"` command line RA3.exe would use
2. allocates a bit of memory in the game, writes the fps there and repoints some `[0xCB8514]` reads at it
3. resumes the game and waits for it to close so Steam still shows you in-game

## Which reads get redirected (the important part)

The render rate gets read in 119 places, for two different things:

**1. Actual frame pacing.** These need the new fps:
- the frame limiter, `frame_ms = 1000 / fps` (`0xBBBC00`)
- frames per logic tick in the main loop, `fps / logic` (`0x63F4F6`), plus a matching check (`0x628C90`)
- a few static inits and object fields that pace frames (ms per frame as float, fps as float etc)

**2. "30ths of a second" as a time unit for effects.** These have to stay 30:
- a static init builds `framesPerMs = fps * 0.001` (`0xCE511C`) and the particle code (`0x6EA76A`) uses it to stamp particle birth times
- the particle manager's "now" is `clientTimeMs * fps * 0.001` (`0x6F6DF0`)
- the GPU particle shader gets its clock from the effect parameter `Time`, set at `0x4DA810` as `clientTimeMs / 1000`, and a preshader multiplies that by a fixed 30. So the shader always counts in 30ths

Redirect the group 2 reads and the CPU birth times run `fps/30` times ahead of the shader clock. The shader does `age = c38.x - birth` (like `296.88 - 1186.6`), gets a big negative age, and the size (`b^age`) and color keyframe math blow up into quads that cover the screen. That's the white/colored flicker every high fps attempt for this game seems to run into. Worst near water because the particles get drawn into the 512x512 water reflection and the water + bloom smear it everywhere.

Default is all the core pacing sites except the `framesPerMs` init (`--core 0-4,6,7`). The particle sim call (`0x61D2BD` -> `0x6FAF80`) also goes through a small accumulator stub so it still runs at 30hz like stock. Only the sim step gets throttled though, the draw bucket rebuild in the same function has to run every frame or you get stale pointers and a crash.

## How I found the flicker

Guessing got me nowhere. Tick rate, frame_ms conversions, 1/30 and 30.0 constants, particle step rate, none of it made a difference. What actually worked:

1. capture a campaign session with apitrace's `d3d9.dll` wrapper (`--trace G:\somewhere\ra3.trace` makes the launcher set `TRACE_FILE`)
2. replay with `d3dretrace -S "*/frame"` to dump every frame, then score frames that differ from both neighbours while the neighbours match each other. Turned out the flashes were periodic, about once per logic tick
3. snapshot every draw call (`-S "<range>/draw"`) in one bad frame and the good frame after it and diff them draw by draw. Identical up to draw #570, a 4 particle GPU batch drawn into the water reflection
4. everything bound for that draw was the same in both frames (shader, textures, render states, vertex data) except the shader clock `c38`. The birth times in the vertex data were exactly 4.00x the clock at 120 fps, which pointed right at the fps based time conversion

## Tiberium Wars and Kane's Wrath

Same design as RA3: render 30 and logic 15 next to each other, same frame limiter, same main loop, same static inits including the `framesPerMs = fps * 0.001` one. Compiled differently though, so exact byte patterns don't carry over. Since v1.1 the pacing reads get found by what they do:

| What | How it's found |
|---|---|
| frame limiter | `mov eax,1000 / xor edx,edx / div [fps]` |
| frames per logic tick | `mov eax,[fps] / xor edx,edx / div [logic]` then a compare with 6 (`cmp reg,6`, or `push 6 ... cmp`) |
| the 64000 one | `mov reg,[fps]` with `mov eax,64000` right after |
| static inits | `fild [fps]` then `fdivr` (1000/fps) or `fstp` (fps). If it's followed by `fmul` it's a time conversion, leave it |
| object field | the one `mov eax,[fps] / mov [esi+x],eax` in a constructor |

On RA3 that picks exactly the same 7 sites as the hand tuned version. Addresses:

- **Tiberium Wars** (`RetailExe\1.10\cnc3game.dat`): render `0xB877C4`, sites `0x548132 0x55D94F 0x55DDDF 0x865660 0xA24B9D 0xA24BE5 0xA26A95`
- **Kane's Wrath** (`RetailExe\1.3\cnc3ep1.dat`): render `0xB7D4D0`, sites `0x5ADCEF 0x5C3C4E 0x5C40DF 0x81AC72 0xA06308 0xA06350 0xA07349`

The RA3 particle throttle doesn't find its spot in C&C3 (particle manager is compiled differently) but neither game needs it, both run at 120 with no flicker.

The game folder comes from Steam's `%command%` (first `.exe` in it, so `RA3.exe`, `CNC3.exe` or `CNC3EP1.exe`) and the real exe comes from the newest `*_1.N.SkuDef` in that folder.

## Soviet and Empire construction (RA3)

Soviet and Empire buildings looked finished the second you placed them, but the real build time still applied. Putting the build on hold showed the right stage, which ended up being the clue.

Build progress is in `StructureUnpackUpdate` (1.13 `0x71FE90`). It converts the start tick and duration into client frames the 30 fps way (`tick / 15 * 1000 * framesPerMs`, with `framesPerMs` stuck at 0.03), then gets "now" from `GameClient::getFrame()`, which is the real drawn frame count. At 120 fps "now" is 4x bigger than the start stamp so progress clamps to 100% on the first frame. On hold it takes a different path that only uses logic frames, that's why hold looked right. Same kind of bug as the particle flicker, two clocks that only agree at 30 fps.

The fix swaps both `getFrame()` reads in there for the current logic frame put through the exact same conversion, so both sides are in the same units. The rising model (W3D anim mode at `0x937DCF`, frame = progress x last frame) and the bar on the building both read this progress so both get fixed. Found with a masked byte pattern: `0x71FED6` in 1.13, `0x735116` in 1.12.

To make it rise smoothly instead of stepping 15 times a second, the whole thing runs in 1/240 s units (the three conversions point at a copy of `framesPerMs` x 8) and "now" adds the engine's between-ticks fraction.

## Game speed and multiplayer timing

The default RA3 scheduler preserves the original two dispatches per tick.
The engine runs phases 1–3 together and phases 4–6 together even at 120 FPS.
The clock uses thirds of a millisecond, with 198 units per tick to match
the stock two 33 ms frames. A held network tick is retried instead of
announcing a new logic tick. Large delays resynchronise the timer.
Interpolation stays in the half-tick that the dispatcher has reached.
The engine sees its normal new-tick signal once on the first batch.
The limiter carries fractional milliseconds forward. The interpolation
window is extended so units keep moving beyond six drawn frames.

The test fixture runs the compiled scheduler, frame limiter and zoom
wrappers against a model of the dispatcher. It checks all 15 supported
FPS settings, a one-second network stall, recovery and the maximum zoom
with a network object. Pairs of schedulers at 30/120, 60/165 and 240/90
FPS must agree on the phase sequence across 300 ticks of modelled input,
including late commands, a render hitch and a 32-bit timer wrap. A local
LAN match with one human slot and AI confirms the runtime mode guards.
These checks do not measure two-client desync.
The older one-phase scheduling path is available only as a diagnostic
option. The default patch and test fixture both call EmitScheduler.

## Camera scrolling (all three games)

Edge scroll, arrow keys and right-drag all add a step every drawn frame, so at 120 the camera went 4x as fast. They all end up in the tactical view's `scrollBy(Coord2D*)` (vtable slot `0xC155B8` in 1.13, found by a byte pattern of the function and then its one vtable reference). That slot now points at a little wrapper that multiplies the delta by `30 / fps` and jumps to the original, so what the view stores stays consistent too. TW and KW get the same wrapper on their scrollBy (TW `0x82F635`, CNCStuff/cnc3_fps_patch had already found it).

## Numpad zoom and rotate (all three games)

Held zoom does `z = 0.96 * z - 1` (in) or `z = 1.05 * z + 1` (out) every drawn frame. The held-key behaviors now call a copy of the view's zoomIn/zoomOut with `m^(30/fps)` and `c * (1 - m') / (1 - m)`, which gives the same zoom per second. The mouse wheel keeps the originals (one step per notch). Held rotate gets its per-frame amount times `30 / fps`: RA3 reads it from a constant, TW and KW from GlobalData, so there it goes through a small stub. TW/KW signatures are CNCStuff/cnc3_fps_patch's.

## TW and KW effects

Ported from CNCStuff/cnc3_fps_patch, same signatures:

- camera move and laser steps add 1/30 per drawn frame (same constant as the model step), now 1/fps
- tracers, cloud/lightning and Anim2D read the absolute frame number but their art is in 30 fps frames. They get `ceil(getFrame * 30 / fps)` (getFrame is slot `78h` here, `74h` in RA3)
- CPU particles step once per call, throttled to 30 calls a second like RA3
- ability placement circles throb with `throbTime * framesPerMs` frames against the drawn frame, so that operand gets `fps / 1000`
- camera shake decays `*0.75` per frame, now `0.75^(30/fps)`

GPU particle expiry and the other "live fps" fixes in cnc3_fps_patch aren't needed here, the unlocker never changes the game's own fps variable.

## Fades (RA3)

Stuff that fades in or out (dying units, cloaking, some effects) gets its fade length in 30 fps frames via `ms * framesPerMs`, but stamps the start and checks progress with `GameClient::getFrame()`, the real drawn frame count. So at 120 fades finished 4x early. The 5 places that touch that clock (fade setters at `0x543AC0`/`0x543B20`, two more that restamp `[obj+338h]`, and the per-frame update at `0x557F70`) now get `ceil(getFrame * 30 / fps)`, same 30hz frame number the Anim2D fix uses.

## Camera zoom-out extra (RA3)

The view's `setZoom` (`0x616BE0` in 1.13) clamps zoom between two values from a small "camera limits" object (`[view+26FCh]`, min 350 and max 550 on stock maps). The call that gets the max (`0x616C8E`) goes through a wrapper that multiplies it by the `zoom` value from the ini, but only when there's no network object (`[0xCECF3C]` is null in skirmish and campaign, set online/LAN). Past about 1.75x you can see the edge of the terrain renderer's draw window at the top of the screen (ground stops in a straight line while objects still draw), and on maps with big height differences it already happens at 1.75x (#10), so the setup goes up to 1.5x and the dll caps the ini value at 1.5.

## Fades (TW, KW)

Same problem as the RA3 fades, different code. A drawable's fade (dying units, and the big ripple the Ion Cannon leaves on the ground, #5) stamps `getFrame()` into `[drawable+454h]` and every frame adds `getFrame - [+454h]` to its progress (`[+21Ch]`, length in 30 fps frames at `[+220h]`), so at 165 the ripple was gone in a blink. The three setters and the update now get the 30hz frame number. A second timer next to it (`[+458h]`, `value += max(1, frames) * rate`) gets the 30hz frame too, and the `max(1, ...)` becomes `max(0, ...)`, otherwise it would still step every drawn frame. KW 1.3 `0x4B45B1`, `0x4B8D65`, `0x4B8EA9`; TW 1.10 `0x46E918`, `0x4730EF`, `0x473233`.

## Battle for Middle-earth II

Same engine family as C&C3/RA3 and the same design: render fps `[0xD9F60C]` = 30 with the logic rate right before it `[0xD9F608]`, except logic is **5** ticks a second, not 15. Each tick is still 6 phases (the C&C3 scheduler code is basically the same), so at 30 fps it's one phase per frame already. It's compiled differently (`cdq / idiv` instead of `xor edx,edx / div`), so it has its own signatures:

- the 8 fps reads that do pacing get the new fps: the `1000 / fps` frame length init and the `fps / logic` frames-per-tick reads. The 436 `fps / 2` inits and the `fimul [fps]` time units are left alone, same rules as the other games
- the frame limiter doesn't use the fps global at all, it waits `1000 / ([engine+0Ch] * netscale)`, `[engine+0Ch]` being `FramesPerSecondLimit` from GameData.ini. That `fild` (`0x63A19C`) reads our fps instead
- the time-based scheduler from the other games, with a 200 ms tick instead of 66.67 (the first test ran 3x fast because it was still the C&C3 tick length). Before each phase BFME2 also tells the client which sub-frame it is (`0x6251A3`), the scheduler does that for the phases it runs itself too
- the game client sets the W3D frame length to 1000/30 at runtime (`0x44BF5C`), which put animations, water and the menu back on 30 fps time. The setter now stores `value * 30 / fps`
- `W3DView::scrollBy` (`0x48C774`, the `SCROLL_RESOLUTION 250` one) gets the same 30/fps step scaling as C&C3

`game.dat` asks for admin rights, so anything measuring it from outside has to run as admin too.

## Uprising rope/trail crash

Uprising has a renderer RA3 doesn't (`0x8B7060` in 1.1, `0x8CF210` in 1.0) that turns a chain of simulated points into a tube: (points - 1) * sides * 4 vertices. It locks a vertex buffer for that (vtable `+0Ch` on `[esi+0A0h]`) and starts writing without checking what came back. When the lock fails it gets 0 and the first write (`mov [eax+ebx],ebp` at `0x8B7B7F`) crashes writing address 0. That's the Desolator crash (#18). Now a failed lock sets the draw count `[esi+94h]` to 0 and leaves the function the same way it does when there are no points, so that effect just doesn't draw for that frame.

## Vehicle and boat sway (RA3, Uprising)

Tanks, cars and boats tilt with a little spring (pitch/roll, plus a slow wobble on boats), same idea as Generals' `Drawable::calcPhysicsXform`. It steps once per drawn frame, so at 240 everything shook 8x fast (#12). RA3 already only steps it once per frame (`locomotor+C4h != getFrame()`, `0x561061` in Uprising 1.1, `0x55C561` in RA3 1.13), so that check now gets the 30hz frame number. On the frames in between the game would normally return "no tilt", so the result of each real step is kept in 16 extra bytes at the end of the drawable's loco info (allocated 80h instead of 70h, including when a save loads) and handed back.

## Linux

Proton and Wine host .NET with their own wine-mono, and that works fine for the drop-in dll. It only failed up to 1.9.4 because of the class name: Wine's `ExecuteInDefaultAppDomain` splits the type name at the last dot and returns E_INVALIDARG (80070057) if there's none, and the dll asked for plain `DllEntry`. Since 1.9.5 it calls `SAGEUnlocked.DllEntry`, so Linux uses the same files as Windows with no launch option and no .NET install.

The old way still exists: under Wine `RA3HighFps.exe` does what the stock launcher does (highest SkuDef for the language, `set-exe` from it, `-config <skudef>`), starts the game suspended, has `CnCFpsUnlocker.dll` patch it from outside (`VirtualAllocEx` / `WriteProcessMemory`, same patch code), then resumes it. If the drop-in dll also loads it sees the game is already patched and does nothing. On Windows the exe just passes through.

## Leftovers

- Particles simulate at 30hz like stock so smoke is a little less smooth than units. Try `--pfx off` if you want to mess with it
- There's a small UI pulse calculation that reads the render rate in a way I didn't bother redirecting. Haven't seen it matter
- Only tested on the current Steam builds (RA3 1.13, TW 1.10, KW 1.3)
