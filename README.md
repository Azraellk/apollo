<img src="assets/logo.png" width="96" alt="Apollo logo">

# Apollo

A browser based on [Helium](https://github.com/imputnet/helium), with its own name, look and colors. It has the same features, because it is Helium underneath.

## Install

Windows 10 or 11.

1. Download [Apollo-Setup.zip](https://github.com/Azraellk/apollo/releases/latest/download/Apollo-Setup.zip) and unzip it.
2. Open **Install Apollo.cmd**.
3. Pick a color and choose **Install Apollo**.

Setup downloads the latest official Helium (about 200 MB) from Helium's GitHub, checks it against its published checksum, and turns it into Apollo on your PC. Windows may warn you because the setup file is not signed.

## Customize

Open **Customize Apollo** from the Start menu to change:

- the color, from presets or any color you like
- light, dark or system mode
- how strong the colors are
- the app icon and welcome page colors (choose **Update Apollo and save look**)

Close Apollo first. You can also change colors inside the browser with the pencil button on a new tab.

## Bring over your Helium data

Tick **Copy my data from Helium** in setup, with Helium closed. This brings your bookmarks, history, logins, extensions and settings. Helium keeps its own copy. If Apollo already had data, it is set aside in a backup folder.

## Update

Apollo does not update itself. Open **Customize Apollo** and choose **Update Apollo and save look** to move to the latest Helium. Do this regularly, because Helium updates include security fixes.

## Uninstall

Use **Windows Settings > Apps**. Your data stays in `%LOCALAPPDATA%\imput\Apollo`; delete that folder to remove it too.

## What still says Helium

- "Helium services" and the privacy policy, because Helium's team runs those servers
- copyright notices
- addresses such as `helium://settings`

## Credits and license

Apollo is an unofficial project and is not affiliated with or supported by the Helium team. All the browser work is theirs, and the [Chromium](https://www.chromium.org/) and [ungoogled-chromium](https://github.com/ungoogled-software/ungoogled-chromium) projects'. Please do not report Apollo problems to them.

This repository contains only the setup tool, not a copy of Helium. It is licensed under [GPL-3.0](LICENSE), like Helium. Helium's source code is at [imputnet/helium](https://github.com/imputnet/helium) and [imputnet/helium-windows](https://github.com/imputnet/helium-windows).
