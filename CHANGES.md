# Changes from Slappy & Grabby

Modified from Slappy & Grabby 0.1.1933 (commit a2d3036) on 28 December 2026.

## 1.4.0

- Whoever you grab walks along with you, for real and in step, as on a leash or hand in hand. They keep the place they had against you when you took hold, and the way they faced. You turn and they go round with you; pull them further than they bend and they step there.
- It goes by their Leash permission: it's the same thing done to them. Not ticked, they're asked. A no, or "Pairs can move me" off, and your grab only bends them. Both need 1.4.0.
- Walked along, your own keys don't move you. `/slappy stop` or the let go key gets you free.
- "They walk along with you" in Moves & marks, a button on the Quick Bar and `/slappy grab walk` switch it off: a grab then works as in 1.3.0.
- Not in duties, PvP or GPose, nor mounted or carrying: there a grab only bends.

New in `source/Fork`: `ForkGrabWalk.cs`. Changed files of the original: `LeadWalk.cs`, `WalkWithPair.cs`, `LeadSwap.cs`, `LeashConsent.cs`, `PairBreak.cs`, `Watchers.cs`, `HandConsent.cs`.

## 1.3.0

Put right:

- Arms don't stretch unless you want it: 0% as it comes, and settings kept from 1.2.0 are put back to 0% once. The slider's still there.
- The marks' colour is your own blood now: it's on every bite, scratch and slap mark on **you**, whoever leaves it. On others it's the colour they've set.
- Bites no longer ask by themselves. They go by the Kiss permission, as they did in the original.

New:

- Slaps redden the skin: one spot slapped over and over. After how many, and how red, are sliders. Every screen counts the slaps it sees, so nothing's sent for it.
- Kisses on skin leave lipstick in the colour the kisser wears, read from the character as it's drawn. Not mouth to mouth. For make-up painted into a face mod there's a colour of your own to set.
- Biting shows a gauge. Keep the button down and draw the mouse down to bite harder. Past the line the skin breaks and it bleeds, down the skin as you're stood or lie. How much your skin takes is yours to set; at 100% it never bleeds.
- Lock in place: whoever's been moved with Grab stays as they were put. Either of you can lock and unlock either of you, with a button, a key or `/slappy stay` and `/slappy stay me`. Moved again while locked, they stay where they're let go of. "Let go of all" unlocks you.
- Marks stay in their place through a change of outfit, and all of them are on bare skin only.

Pairs need 1.3.0 too, to see locks, lipstick, blood and each other's blood colour.

New in `source/Fork`: `ForkLock.cs`, `ForkPrints.cs`. Changed files of the original: `Kiss.cs`, `Interaction.cs`, `HandConsent.cs`, `KeyCombos.cs`, `SettingsCatalog.cs`.

## 1.2.0

(1.1.0 was never published: what it had is in here, but for its automatic helpers.)

Grab, a new mode for your hands:

- What you take hold of comes along: a head, a neck, a shoulder, an arm, a leg, all of them. Hold and drag; scroll for nearer and further.
- It goes by weight and joints. The neck gives first, then the back, then the hips; pulled further they step after you. Let go of, they swing back.
- Let go of the button and the hand keeps hold: walk off and they come with you. A click lets go.
- Only drawn: nobody's character is really moved. Pairs with 1.2.0 see it too, and can turn it off for themselves ("Pairs can move me").

Reaching:

- Hands go where you click and stay till you let go: any angle, behind you, through anything. The shoulder, turning away and the distance no longer take them off.
- Arms get longer for what they can't reach, as far as a slider allows (50% as it comes, up to 200%).
- On yourself a hand lies where you clicked. Before, it was moved to a spot your arm had an easier way to.

Placing hands:

- A hand goes to the very spot under the mouse, to the millimetre. Before, to the nearest of the skin's points, up to 2 cm off, and close up there often was none near enough.
- Clicking hair on a head holds the head through it. "Hold the head, not the hair" off: it pulls that lock, as before.
- "Only them": the mouse goes through your own body. With a button and a key.
- An ear is only taken where the ear is, not anywhere in the circle round it.
- A hand that's on someone can be turned, shifted, lifted, tilted, rolled and closed with sliders, up to 30 cm off and right round. The wheel turns it, with the grab key held.

Horns:

- A hand on a horn closes round it, as thick as it is there, and slides along it. Horns are found by their shape, in the face's model, a hair or headgear mod.
- An Au Ra's horns no longer have an ear's circle in front of them, that took the grab.

Scratches:

- Every nail draws its own line, from where that fingertip really is. Before, four lines were drawn round the palm's spot.
- Scratches and bites show on bare skin only, never on what's worn over it. They lie flat on the skin from every side.
- Pairs need this version too to see each other's new scratches.

All of it has a switch in Moves & marks. With "Reach anywhere", "Exact spot", "Hold the head, not the hair", "Hands close round horns" and "Wheel turns the hand" off, grabs are posed exactly as in 1.0.2.

Changed files of the original: `Hands.cs`, `Interaction.cs`, `SkinPoints.cs`, `SkinTrack.cs`, `ElbowSwing.cs`, `KeyCombos.cs`, `Plugin.cs`, `SettingsCatalog.cs`. New in `source/Fork`: `ForkGrab.cs`, `BodyPull.cs`, `ForkPick.cs`, `SkinRay.cs`, `ForkHands.cs`, `HandTweak.cs`, `ForkHorns.cs`, `HornShape.cs`.

`tests/ForkPose` now also puts hands on a second body, from the click to the posed hand, and pulls that body about.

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
