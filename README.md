# Steppy & Grabby

A Dalamud plugin for FFXIV. **18+ only.** An unofficial fork of [Slappy & Grabby](https://github.com/CandyAppleUwU/SlappyGrabby) 0.1.1933 by CandyApple.

## Install

1. Turn **Slappy & Grabby** off in `/xlplugins`. The two can't run together.
2. In `/xlsettings` > **Experimental** > **Custom Plugin Repositories**, add
   `https://raw.githubusercontent.com/ambychannel/SteppyGrabby/main/repo.json` and save.
3. Install **Steppy & Grabby** from `/xlplugins`.

The first start copies your Slappy & Grabby settings, sync code and pairs. The original's files are only read.

## What it adds

| | How | Command |
|---|---|---|
| Feet | Feet mode, then the grab key: left button left foot, right button right foot. Hold to place, click to stomp. Scroll turns the foot, Shift + scroll presses. | `/slappy feet`, `/slappy stomp left` |
| Quick Bar | Up to 5 rows of 12. Click an empty slot to fill it. **Keys** has every keybind, **Moves** the new moves, **Commands** any chat command you type. | |
| Bend | Hips, sideways, twist, knees and head on sliders. | `/slappy bend 60`, `/slappy pick` |
| Breathing | Speed and depth sliders, or out of breath and calming down. | `/slappy breathe 40`, `/slappy catch` |
| Bite | Bite mode, then the grab key and click. Leaves a mark. | `/slappy bite` |
| Scratch | Scratch mode, then put a hand on skin and slide it. | `/slappy scratch` |

Every slider is in `/slappy moves`.

## Other players

- Only pairs, never strangers. Feet and nails need the pair's Touch permission. Bites are asked about by themselves, not along with kisses.
- Marks on a pair show only if they run this fork and haven't turned **Marks on me** off.
- Pairs on the original plugin still see your grabs and leashes. They don't see the new moves, and see a bite as a kiss.
- Syncing uses the original's server unless you set your own in the settings.

## Build

`dist/SteppyGrabby.zip` is the current build, and `repo.json` points at it.

For a new one by hand: raise `<Version>` in `source/GrabbySlappy.csproj`, build it, put the `latest.zip` it makes in `dist` as `SteppyGrabby.zip`, and raise `AssemblyVersion` in `repo.json`.

With `.github/workflows/publish.yml` in place, GitHub does all of that for every push: builds, tests, makes a release and updates `repo.json`. Pull before the next push then: `repo.json` changed.

By hand, with the .NET 10 SDK and Dalamud's dev files: `dotnet build source/GrabbySlappy.csproj -c Release -p:Platform=x64`

Tests: `dotnet run --project tests/ForkMath`, and `dotnet run --project tests/ForkPose -- <built dll>` with `DALAMUD_HOME` set.

The fork's code is in `source/Fork`. Changes to the original's files are small, and listed in [CHANGES.md](CHANGES.md).

## Licence and credits

GPL-3.0, as the original. If you share a build, share its source.

- [Slappy & Grabby](https://github.com/CandyAppleUwU/SlappyGrabby) by CandyApple: everything not in `source/Fork`
- [Aftertouch](https://github.com/AdysonLN/Aftertouch) by AdysonLN and [Ape](https://github.com/link-0402/AnatomyPhysicsPosingEngine) by link-0402, both GPL-3.0, included here as folders
- Shutter sound: ["Camera Shutter, Fast, A.wav"](https://freesound.org/people/InspectorJ/sounds/360329/) by InspectorJ ([www.jshaw.co.uk](https://www.jshaw.co.uk)) of Freesound.org, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Trimmed, made mono, and its volume changed.
