# Game sounds (G3b)

Drop the game's sound files in this folder, then run **FiFini ▸ Build Scene**: the `Game feel` scene step
(`Editor/Game/FeelSceneStep.cs`) puts every file it finds into the matching slot of the `GameAudio` component
(object *Simulation ▸ Game Feel*). A missing file is not an error: `GameAudio` plays a simple sound synthesised at
start-up instead (`Core/Game/GameFeelSynth.cs`), so the game has audio without any file here.

Use only sounds you are allowed to ship: **free-licensed, CC0 (public domain) recommended**. Keep a note of the source
and licence of every file (e.g. in a `CREDITS.txt` next to them). No recordings of real clubs' chants, stadium
announcers, brand jingles or anything that names a real team or player.

## Expected files

Name = file name without extension; `.wav` or `.ogg` (if both exist, `.wav` wins). Mono is fine for everything
except the crowd files, which may be stereo. 44.1 or 48 kHz.

| Name | Played | Length | Loop | Notes |
|---|---|---|---|---|
| `kick` | 3D at the ball when it is kicked | 0.1–0.3 s | no | Boot on ball, punchy low thump. Volume scales with the shot speed |
| `net` | 3D at the ball when it first touches the goal net | 0.3–0.8 s | no | Soft swish / rustle of the net, maybe a light thud |
| `post` | 3D at the contact point when the ball hits a post or the crossbar | 0.5–1.5 s | no | Metallic "clang" with ring-out. Volume scales with the impact speed |
| `bounce` | 3D at the contact point for ground / wall bounces | 0.1–0.25 s | no | Short, dull ball bounce on grass. Played often: keep it subtle |
| `crowd_loop` | 2D, always, a little louder while the ball is in the air | 10–30 s | **yes** | Stadium ambience (murmur, distant chants without words). Must loop without a click (start and end matching). Set the import to *Load In Background* / *Streaming* if large |
| `crowd_cheer` | 2D when a goal is scored | 2–4 s | no | Crowd erupting, then dying down |
| `crowd_groan` | 2D after a miss, save, post or block | 1–2 s | no | Disappointed "ooh" |
| `whistle` | 2D when a level starts | 0.5–1.5 s | no | Referee whistle (one short + one long blast is nice) |
| `ui_click` | 2D, for menu / HUD buttons (`GameAudio.Instance.PlayUiClick()`) | < 0.1 s | no | Soft click or tick |

Trim silence at the start of every one-shot (the sound must start on the event), and normalise peaks to about −1 dBFS.
The mix (volume per sound, crowd levels, 3D distance) is set on the `GameAudio` component.
