<p align="center">
  <img src="icon.png" alt="Skydimo logo" width="128">
</p>

<h1 align="center">Skydimo for LoupixDeck</h1>

<p align="center">
  <a href="https://github.com/Vencite/LoupixDeck.Plugin.Skydimo/releases"><img src="https://img.shields.io/github/v/release/Vencite/LoupixDeck.Plugin.Skydimo?style=flat-square&label=version&color=b388ff" alt="Latest version"></a>
  <a href="https://github.com/RadiatorTwo/LoupixDeck"><img src="https://img.shields.io/badge/LoupixDeck-1.72%2B-2a2a32?style=flat-square" alt="LoupixDeck 1.72 or later"></a>
  <img src="https://img.shields.io/badge/platform-Windows-2a2a32?style=flat-square" alt="Windows">
  <a href="https://github.com/Vencite/LoupixDeck.Plugin.Skydimo/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/Vencite/LoupixDeck.Plugin.Skydimo/ci.yml?branch=main&style=flat-square&label=CI" alt="CI status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-2a2a32?style=flat-square" alt="MIT license"></a>
</p>

Control your [Skydimo](https://skydimo.com/) ambient lights from [LoupixDeck](https://github.com/RadiatorTwo/LoupixDeck).

Press a key to change the mode, turn a dial to change the brightness. The keys always show what is on.

![The lights change from Work to Music and Screen, then go off and on](images/deck.webp)

There is nothing to configure. If Skydimo isn't running, pressing a key starts it.

## Install

You need Windows, Skydimo 3 and LoupixDeck 1.72.0 or later.

1. In LoupixDeck, open the Plugins window and install **Skydimo** from the store. You can also download the ZIP from [Releases](https://github.com/Vencite/LoupixDeck.Plugin.Skydimo/releases) and install it there.
2. Turn the plugin on for your deck.
3. Drag actions from the **Skydimo** group to your keys and dials.

## What you get

| Action | Where | What it does |
| --- | --- | --- |
| **Screen**, **Work**, **Music**, **Chill** | Key | Switch to a mode. Press again to go back to what you had before |
| **Custom mode** | Key | Your own mix of effect, color and brightness, with your own name |
| **All effects** | Key | One key for any effect in Skydimo |
| **Lights on/off** | Key | Turns the lights on or off |
| **Brightness** | Dial | Turn to dim, press to turn the lights on or off |
| **Ambilight strength** | Dial | Turn to make the screen colors stronger or weaker, press for the normal level |

If you have more than one Skydimo device, you can control each one separately or all together.

### Make your own mode

<p align="center">
  <img src="images/custom-mode.png" alt="Custom mode settings: name, effect, color and brightness" width="560">
</p>

Put **Custom mode** on a key and choose a name, effect, color and brightness. Leave the color or brightness empty to keep the current one. You can add as many as you like, for example Movie, Reading and Party.

## Good to know

- Icons and labels are normal LoupixDeck layers, so you can change them.
- Colors and other effect settings come from Skydimo.
- Tested with Skydimo 3.0.2 and one LED strip (SK0127).

## Something doesn't work?

- **Ambilight strength shows a dash.** It works only while Screen Mirror is on. Press **Screen** first.
- **A dial action does nothing on a key.** Brightness and Ambilight strength are only for dials.

## License

[MIT](LICENSE). To build the plugin yourself, see [DEVELOPMENT.md](DEVELOPMENT.md).

This is an unofficial, community-made plugin. It is not affiliated with or endorsed by Skydimo. Skydimo and its logo belong to their owner. The plugin contains no Skydimo code or artwork: it talks to the Skydimo app installed on your computer, which has its own license and terms.

The animation is drawn from the plugin's own icons and states, with example values. The keys have a dark gray background set in LoupixDeck.
