# Questi

A desktop program where an AI makes animations and a person reviews them.

It is a general tool for game animation: bodies, objects and moves come from your own files and projects, nothing is built in. Roblox is the first supported format. Animation export for Blender, Unity and Godot is planned.

The AI works through a command line tool or an MCP server. The person watches the result in a window and leaves comments on exact moments and body parts, with drawings or reference pictures where words are not enough. The AI reads the comments and makes the next version.

**Status:** early, for Windows. You need the .NET 10 SDK.

```
dotnet run --project src/Questi.App
.\questi help
```

## What it does
- **Projects with many moves.** Start one from an empty pose, write a goal, comment, draw on frames, attach reference videos, and send everything to the AI at once. New versions appear in the window by themselves.
- **Movement by saying what should happen:** points that reach, look, stand or hold, jumps under gravity, loops, limbs that repeat each other, layers.
- **Objects** on any body part, also your own from a `.glb` file. They can change hands, be thrown and caught. Sets of objects can be saved as presets.
- **Several characters in one move,** which can touch, throw to, lift and carry each other.
- **Checks** that tell the AI about jerks, sliding feet, impossible bends and parts that go through each other.
- **Small changes without the AI:** sliders for speed, holds and strength.
- **Roblox:** animations out (`.rbxmx`) and in (`.rbxmx`, `.rbxm`).

## Your own bodies
In the window: NEW MOVE, IMPORT BODY. By command: `questi import-body horse.glb --height 7`. Both take `.glb`, `.rbxm` and `.rbxmx` files, with separate parts or, in a `.glb`, a mesh that bends with its bones. The copies are kept in a folder called `rigs` next to this file. Questi comes with two plain ones, Male and Female.

## Connect an AI
With Claude Code installed, SEND starts Claude in the background and the window shows its steps. Your own chat works as well: an AI program that supports MCP can use Questi directly. Publish a copy, then add it, here for Claude Code:

```
dotnet publish src/Questi.Cli -r win-x64 --self-contained false -o build/questi
claude mcp add --scope user questi -- <this folder>/build/questi/questi.exe mcp
```

Reading videos needs `ffmpeg.exe` and `ffprobe.exe` in `external/ffmpeg` or on the PATH.

## Credits
The bodies Male and Female are made from the [Universal Base Characters](https://quaternius.com/packs/universalbasecharacters.html) by [Quaternius](https://quaternius.com), released under [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). Textures were replaced by a plain grey suit, the arms lowered and the size changed. Their hand poses come from his [Universal Animation Library](https://quaternius.com/packs/universalanimationlibrary.html) 1 and 2, CC0 1.0 as well. You can [support Quaternius on Patreon](https://www.patreon.com/quaternius).

Questi is not affiliated with or endorsed by Roblox Corporation.
