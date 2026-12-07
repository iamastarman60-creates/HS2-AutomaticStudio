# Automatic Studio (HS2 StudioNEOV2)

https://github.com/user-attachments/assets/e704eb44-892a-42d7-ac0a-3313e72ce6fc

<img width="2552" height="1440" alt="Expressions" src="https://github.com/user-attachments/assets/783e0f7d-46d1-4806-9569-32d32757176a" />
<img width="2552" height="1440" alt="Single Track Timeline Bake" src="https://github.com/user-attachments/assets/2fd1ae10-43da-4c21-a381-64de368bd4ef" />
<img width="2552" height="1440" alt="Sequence Builder" src="https://github.com/user-attachments/assets/b79a0701-b4fa-4d1f-b14d-5c80718018cb" />
<img width="2552" height="1440" alt="Amimations" src="https://github.com/user-attachments/assets/cec7731a-4423-4af6-9210-0ac6d5398005" />
<img width="2552" height="1440" alt="Lighting" src="https://github.com/user-attachments/assets/b1fdc4e8-a6c5-4bb2-814c-ed09a05c9c7f" />


A lane-based action sequencer and scene automation plugin for **Honey Select 2 (StudioNEOV2)**. Build multi-character animation, pose, expression, lighting, and fog sequences in plain "do this → then do this" order, chain reusable presets together, and bake everything into a single **Timeline** track for frame-accurate **VideoExport** rendering.

## Features

* **Lighting & Environment (Tab 1):** 1-click Auto-Rig setups (`Front Key`, `3-Point Studio`, `Dramatic Rim`, `Warm Sunset`, `Cool Night`), Studio light spawning & aiming, and smooth ambient/fog/shadow blending.
* **Persistent Expressions & Gestures (Tab 2):** Native Studio eyebrow/eye/mouth patterns, hand gestures, and granular 0–200 blendshape overrides that persist across animations and poses until replaced.
* **Fast Paginated Browsers (Tabs 3 & 4):** Searchable access to all Studio poses (with Undo) and all base-game + Sideloader animations with background clip-length measurement.
* **Multi-Lane Sequence Builder (Tab 5):**
  * Runs multiple Character lanes alongside Global Lighting and Environment lanes simultaneously.
  * Automatic FK/IK handoffs when transitioning between Poses and Animations.
  * Preset chaining with **`+ Append`**, automatic `[Wait]` sync spacers, and independent per-sequence playback speeds.
  * Auto-spawns missing Studio lights when loading `.json` presets into a fresh scene.
* **Save & Export:**
  * Saves standalone `.json` presets in `UserData\AutomaticStudio\Sequences\`.
  * Automatically embeds and restores sequences inside Studio `.png` scene cards (`ExtensibleSaveFormat`).
  * **1-Click Bake to Timeline 1.5.6:** Drives the entire sequence from a single global master track (`AutomaticStudio -> Sequence Time`) so you can layer camera tracks and render stutter-free MP4/GIFs via **VideoExport**.

## Requirements

**Required** *(pre-installed in BetterRepack and HF Patch)*:
* **Honey Select 2** (`StudioNEOV2`)
* **BepInEx 5.4+**
* **IllusionModdingAPI (`HS2API`)**
* **HS2 BepisPlugins** (`HS2_ExtensibleSaveFormat`, `HS2_Sideloader`)

**Optional (for Baking & Video Rendering):**
* **Timeline 1.5.6+**
* **VideoExport 2.1.1+**

## Installation

1. Download the latest `HS2_AutomaticStudio_vX.X.X.zip` from the [Releases](https://github.com/iamastarman60-creates/HS2-AutomaticStudio/releases) page.
2. Extract the archive directly into your Honey Select 2 root directory (the folder containing `StudioNEOV2.exe` and `BepInEx\`).
3. Confirm the file is placed at:
   `BepInEx\plugins\AutomaticStudio\AutomaticStudio.dll`

## Quick Start

1. Launch **StudioNEOV2** and click the **Automatic Studio** camera icon on the bottom-left toolbar.
2. Add one or more characters in Studio Workspace (they appear automatically in the top **Active Character** bar).
3. Queue actions from **Tabs 1–4** (`+ Queue`), switch to **Tab 5 (Sequence)**, and press **▶ Play**.
4. Click **Save .json** to store reusable blocks, and use **Presets → + Append** to chain multiple presets back-to-back.
5. Click **Bake to Timeline 1.5.6**, optionally add camera keyframes in Timeline, and render via **VideoExport** (`Limit By: Timeline`).
