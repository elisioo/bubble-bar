<p align="center">
  <img src="docs/images/hero.png" alt="Bubble Bar at the bottom of the screen, with the verse of the day floating above a mountain lake at sunrise" width="900">
</p>

<h1 align="center">Bubble Bar.</h1>

<p align="center">
  A floating taskbar for Windows 11 that moves like water,<br>
  and greets you with a Bible verse every day.
</p>

<p align="center">
  <a href="LICENSE"><img alt="license: MIT" src="https://img.shields.io/badge/license-MIT-blue"></a>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4">
  <img alt="made with C# and WPF" src="https://img.shields.io/badge/made%20with-C%23%20%C2%B7%20WPF-512BD4">
  <img alt="no packages to download" src="https://img.shields.io/badge/packages-none-brightgreen">
</p>

<p align="center">
  <a href="#get-started">Get started</a> ·
  <a href="#three-designs">Designs</a> ·
  <a href="#verse-of-the-day">Verse of the day</a> ·
  <a href="#make-it-yours">Make it yours</a> ·
  <a href="#questions">Questions</a>
</p>

---

## What you get

- **Your apps as bubbles.** Pinned and open apps sit together, and a small mark shows which ones are open and which one you're using.
- **A bar that feels alive.** It ripples when you hover over, open or switch apps, and moves with your music.
- **A board for today's tasks.** Pin sticky notes, drag them around, and stamp them "shipped" when they're done.
- **A verse every day.** Large text floats in the middle of your screen until you click **Amen**.
- **Everything at a glance.** Clock, battery, Wi-Fi, volume, network speed, memory, and whether your mic or camera is in use.
- **Music controls.** The current song appears while it plays. Hover over it to pause or skip.
- **Easy on the battery.** When you unplug, music stops moving the bar, and you can choose when it moves. When the screen is off or the PC is locked, the bar rests completely.
- **Safe to try.** Your Windows taskbar is only hidden. It comes back when you quit Bubble Bar, even if Bubble Bar crashes.

## Three designs

Switch between them at any time in the settings.

**Droplets.** Every app is a drop of water. Open apps that sit side by side melt into one pool.

<p align="center"><img src="docs/images/design-droplets.png" alt="Droplets design: round drops, with two open apps joined together" width="900"></p>

**Waterline.** Open apps float on the surface and closed apps rest below it. A little flag marks the app you're using.

<p align="center"><img src="docs/images/design-waterline.png" alt="Waterline design: open apps floating on a wave across the bottom of the screen" width="900"></p>

**Classic.** Calm, simple pills with no water.

<p align="center"><img src="docs/images/design-classic.png" alt="Classic design: apps together in one rounded pill" width="900"></p>

## Get started

You need **Windows 11** and the free [.NET SDK](https://dotnet.microsoft.com/download). Bubble Bar is built and tested with version 10.

1. On this page, choose **Code**, then **Download ZIP**, and unzip it into a folder you'll keep.
2. Open that folder, right-click an empty space and choose **Open in Terminal**.
3. Run this command:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```

It builds `app\BubbleBar.exe` and opens it. The build downloads nothing, and you don't need to be an administrator.

**Do these next:**

1. Right-click an empty part of the bar and choose **Customize bubble bar**.
2. Open **Apps** and add your favorites.
3. Turn on **Start with Windows** under **Bubbles**, so the bar opens when you sign in.

## Today's board

Click the sticky note on the bar to open a pinboard for the day's work. The note on the bar fills up as you finish things.

<p align="center"><img src="docs/images/board.png" alt="Today's board: colored sticky notes on a dotted pinboard, two of them stamped shipped" width="900"></p>

- Type a task and press **Enter** to pin it. Pick its color below the notes, or type the area: `#frontend`, `#backend`, `#database`, `#devops`, `#bug` or `#todo`. Short forms like `#ui`, `#api`, `#db` and `#ops` work too.
- Click the circle to ship a note. Drag notes anywhere, double-click to edit, and right-click for more.
- Unfinished notes stay until they're done, and show since when. Shipped notes come down the next day.
- Drag the board by its top or any empty spot to move it. It opens there next time. Double-click its top to put it back above the bar.
- The board closes when you click elsewhere. Click its pin to keep it open while you work.
- To turn it off, open the settings, then **Bubbles**, then **Today's board**. Your notes are kept.

With the keyboard: **Tab** moves between notes, **Space** ships one, **Enter** edits it, **Delete** takes it down and **Esc** closes the board.

## Verse of the day

A new verse floats in the center of your screen each day, chosen to help you stay close to God and keep moving forward.

- It's only text, so your clicks pass through to whatever is underneath.
- Click **Amen** and it stays away until tomorrow.
- To see it again, right-click the bar and choose **Read today's verse again**.
- There are 494 verses, so none repeats within a year. They're built in and work without internet.
- To turn it off, open the settings, then **Bubbles**, then **Verse of the day**.

The wording comes from the [Berean Standard Bible](https://berean.bible), which is in the public domain. To use your own verses, edit [`src/verses.txt`](src/verses.txt) and build again. Each line is `reference|text`.

## Make it yours

Right-click the bar and choose **Customize bubble bar**. Changes show right away and save themselves.

<p align="center"><img src="docs/images/settings.png" alt="The settings window: designs, colors and sizes on the left, and switches for each bubble on the right" width="900"></p>

Start from one of six looks, or pick your own colors, size and transparency.

<p align="center"><img src="docs/images/looks.png" alt="Six looks: Lake, Midnight, Graphite, Rose, Forest and Light" width="900"></p>

## Clicks to know

| Where | Do this | What happens |
|---|---|---|
| An app | Click | Opens it, brings it forward, or minimizes it |
| An app | Middle-click | Opens a new window |
| An app | Right-click | Pin, move, unpin or close |
| Four dots | Click | Opens the Start menu |
| Arrow | Click | Shows the hidden icons |
| Wi-Fi, volume, battery | Click | Opens quick settings |
| Wi-Fi, volume, battery | Scroll | Changes the volume |
| Wi-Fi, volume, battery | Middle-click | Mutes or unmutes |
| Clock | Click | Opens the calendar and notifications |
| Sticky note | Click | Opens or closes today's board |
| Network speed | Click | Opens network settings |
| Memory | Click | Opens Task Manager |
| Empty part of the bar | Right-click | Opens settings and more |

## Questions

<details>
<summary><b>How do I get my normal taskbar back?</b></summary>
<br>

Right-click the bar and choose **Quit bubble bar**. To see both at once, choose **Show Windows taskbar** instead.
</details>

<details>
<summary><b>How do I remove it completely?</b></summary>
<br>

1. Right-click the bar and turn off **Start with Windows**.
2. Right-click again and choose **Quit bubble bar**.
3. Delete the folder.
</details>

<details>
<summary><b>Will it slow down my PC?</b></summary>
<br>

At rest, it used about 1% of one processor core on the laptop it was made on. Droplets and Waterline use more while they move, especially with music playing.

On battery, the bar stays still while music plays, which brought Droplets down from about 45% of one core to about 1%. To change this, open the settings, then **Bubbles**, then **Move with music**:

- **Always:** moves on battery too, which uses more battery.
- **When charging:** moves only while plugged in. This is how it starts.
- **Never:** stays still, but still shows the song and its controls.
</details>

<details>
<summary><b>Does it collect anything about me?</b></summary>
<br>

No. Bubble Bar doesn't send anything over the internet. Your settings stay in `app\config.json` and your notes in `app\notes.json` on your PC. Both are left out of the repository.
</details>

<details>
<summary><b>What are its limits?</b></summary>
<br>

- The bar shows on your main screen only.
- It has been tested on one Windows 11 laptop with a 1920 × 1080 screen. Windows 10 hasn't been tested.
- It hides while a game or video is full screen.
</details>

## For developers

It's plain C# and WPF on the .NET Framework 4.8 that comes with Windows, with no packages. [`build.ps1`](build.ps1) compiles everything in `src` in one step.

| File | What it does |
|---|---|
| [`Bar.cs`](src/Bar.cs) | The bar's window, menus and screen space |
| [`Water.cs`](src/Water.cs) | The Droplets and Waterline drawing and motion |
| [`Dock.cs`](src/Dock.cs) | The Start button and your apps |
| [`Bubbles.cs`](src/Bubbles.cs) | Status, music, network and memory |
| [`Notes.cs`](src/Notes.cs) | The notes themselves, saving them, and their bubble |
| [`Board.cs`](src/Board.cs) | Today's board |
| [`Verse.cs`](src/Verse.cs) | The verse of the day |
| [`SettingsWindow.cs`](src/SettingsWindow.cs) | The settings window |
| [`Startup.cs`](src/Startup.cs) | Opening at sign-in |
| [`Program.cs`](src/Program.cs) | Start and quit, and bringing the Windows taskbar back |

Found a bug or have an idea? Open an issue. Pull requests are welcome.

## License

[MIT](LICENSE). Use it, change it and share it.

<p align="center"><i>"I press on toward the goal."</i><br>Philippians 3:14</p>
