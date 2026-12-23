# Questi

A desktop program where an AI makes animations and a person reviews them.

The AI works through a command line tool. The person watches the result in a window and leaves comments on exact moments and body parts, with drawings or reference pictures where words are not enough. The AI reads the comments and makes the next version.

**Status:** early. A project holds many moves. Start one from an empty pose, write comments, draw on frames, attach reference videos, and send the critique of all moves to the AI at once. The command line tool lets an AI describe a move, check it for mistakes, see it as one picture, change it as a text file with key poses, save new versions and answer. New versions appear in the window by themselves.

```
dotnet run --project src/Questi.App
questi help
```

Built in C# for Windows. The first supported character is the Roblox R15 body.

Reading videos needs `ffmpeg.exe` and `ffprobe.exe` in `external/ffmpeg` or on the PATH.
