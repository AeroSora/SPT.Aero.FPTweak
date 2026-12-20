# Aero.FPTweak

First-person weapon and camera motion for SPT: sway, a walk animation, headbob, viewmodel positions, active aim, sprint poses, wall handling and jump camera motion, with an aiming field of view.

## Requirements

- SPT 4.1.x (developed and tested on 4.1.6; client only, nothing is installed on the server)
- Optional: Fika (tested with Fika.Core 2.4.4) so other players see your tactical sprint and active aim

## Installation

Copy the `BepInEx` folder from the release archive into your SPT folder, so that the mod ends up in:

```
BepInEx/plugins/Aero.FPTweak/Aero.FPTweak.dll
BepInEx/plugins/Aero.FPTweak/Aero.FPTweak.Curves.json
BepInEx/plugins/Aero.FPTweak/Aero.FPTweak.WalkLoop.json
BepInEx/plugins/Aero.FPTweak/Aero.FPTweak.AimWalkLoop.json
BepInEx/plugins/Aero.FPTweak/Aero.FPTweak.Overrides.txt
```

If you play with Fika, also copy the `BepInEx` folder inside `Fika Compat Patch` into your SPT folder. It adds the
Fika sync next to the mod:

```
BepInEx/plugins/Aero.FPTweak/Aero.FPTweak.Fika.dll
```

Without Fika, leave the patch out. Keep the data files next to the DLL; the mod reads them from its own folder.

## Features

Most features have settings in the BepInEx configuration manager (F12).

- Look and sway: look sway, weapon sway, directional sway, parallax with shot kick, viewport delay (weapon deadzone), and a head tilt when aiming that follows the height of the sight.
- Walking: a walk animation in hipfire and when aiming down sights, weapon noise, and the weapon turning when you lean.
- Headbob: footstep punch, camera roll, sidestep tilt, and a camera bob boost with a tuner panel (F2 by default).
- Viewmodel position: idle, crouch and aiming offsets, and a shoulder push when you aim in.
- Active aim: hold the active aim key (Mouse4 by default) to move the weapon into the pose and release to leave it. Pose, transition speed and settling are adjustable.
- Sprint: a sprint pose (screen offset), a look-down pan, a uniform run animation, sprint camera coupling and a spring return to idle.
- Tactical sprint: the look only; it is applied automatically.
- Walls: corner adjust with its hipfire shot correction, wall stow and wall pull-back.
- Jumping: camera motion for jumps, landings and ledge drops.
- Aiming controls: right mouse button gestures (tap to aim, hold for active aim, hold while aiming to zoom) and zoom.
- Field of view: an aiming field of view and a wider field of view slider.

## Per-weapon camera bob

`Aero.FPTweak.Overrides.txt` sets the camera bob for single weapons. Each line assigns an intensity to one or more weapon template IDs from the SPT item database:

```
id1, id2, id3 = intensity
```

Intensity 0 is no bob, 1 is the game's own and higher values are stronger. Lines starting with `#` are comments. If an ID appears more than once, the last line wins. Weapons not listed use the setting "Weapon animation camera bob strength". Press F4 during play to reload the file. The tuner panel (F2 by default) writes lines to this file for the weapon in your hands.

## Multiplayer (Fika)

With `Aero.FPTweak.Fika.dll`, your tactical sprint, your active aim and the weapon pose of active aim are sent to the other players in the raid. They see it when they also have the mod with `Aero.FPTweak.Fika.dll`. Players without the mod can join your raid. They are sent nothing and see the game's own animations.

## Compatibility

Stance Overhaul is not supported together with this mod. Disable it while this mod is installed.

To use another field of view mod, turn off "Field of view and right mouse hold (RESTART)" and restart the game. FPTweak then leaves the field of view and the right mouse button alone: its aiming field of view, wider slider, zoom, tap to aim and hold for active aim are all off. Active aim still works on its own key.

## License

MIT, see [LICENSE](LICENSE).
