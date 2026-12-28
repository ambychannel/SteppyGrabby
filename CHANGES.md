# Changes from Slappy & Grabby

Modified from Slappy & Grabby 0.1.1933 (commit a2d3036) on 28 December 2026.

## 1.0.2

Lighter, and otherwise the same - this time in the original's code too:

- GPose: your own actor is found by comparing names as the game has them. Before, both were read into text again each time, a hundred times a frame and more.
- Bones looked up by a name put together on the way (`$"j_te_{side}"`, some 230 places) no longer make a string of it each time: `BoneText.cs`.
- The steps of each frame are listed once, not made anew every frame: `FirstSteps`, `FrameSteps` in `Plugin.cs`. The same steps in the same order.
- The list of your keys is only made again when one changes; an arm's place in the joint limits is found without a search made for it.
- Gone: seven fields nothing looked at. The fork's bone names are the original's own tables where it has them.

`tests/ForkPose print` also writes down what the original's hands and arms do, to compare two builds.

## 1.0.1

Fixed:

- The Quick Bar's tail button did nothing. It's under Keys now ("Grab tail"), and a bar saved by 1.0.0 is put right by itself.
- Both feet moved at once: one of them could lag behind.

Lighter, and otherwise the same:

- The first bite or scratch no longer unpacks all the props (some 230 MB) for the one picture its mark is drawn with.
- The Quick Bar's Moves and Keys buttons are made once, not every second.
- Marks and smoke on screen together are handed to the graphics card once a frame, not twice.
- Less left for the game to clear up while bending, breathing, scratching, and in what's synced with nothing going on.

`tests/ForkPose`: checks of the Quick Bar's slots, `bench` for timings, `print` to compare the poses of two builds.

## 1.0.0

New files, all in `source/Fork`: feet, bending, breathing, biting, scratching, marks, Quick Bar keys and commands, settings window, settings import.

Changed files of the original:

- `Plugin.cs`: the fork's steps in the frame and bone updates, `/steppy`, its settings, refusing to start beside the original
- `QuickBar*.cs`: 60 slots instead of 10, rows and slots in a row on sliders, three new groups, on by default
- `Interaction.cs`, `Hands.cs`, `Undress.cs`, `MilkKey.cs`, `ToyBox.cs`, `Phone.cs`, `Watchers.cs`, `Crouch.cs`, `PhoneMouse.cs`: keys can be pressed or held from the Quick Bar
- `Kiss.cs`, `Expressions.cs`: a kiss can be a bite, asked about by itself
- `RemoteHands.cs`: one more field in what's synced (`sgx`)
- `RpSmoke.cs`: marks are drawn with the props' smoke
- `Leash.cs`: the camera doesn't zoom while the wheel turns a foot
- `KeyCombos.cs`, `SettingsCatalog.cs`, `SettingsWindow.cs`, `HandConsent.cs`: four new keybinds, two permission texts, the window's title
- `GrabbySlappy.csproj`: name and version

Sounds, leash models, props and part of the icons aren't in the original's source. They were taken from its 0.1.1933 release.
