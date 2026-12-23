namespace Questi.Cli;

public static class Guide
{
    public const string Text = """
        HOW TO ANIMATE WITH QUESTI

        The user judges how it looks. You cannot see motion, so look at pictures and numbers after every change.

        1. questi comments            what the user wants, for all moves
        2. questi draft --move X      writes draft.json with the current animation as key poses
           Add --length 0.8 --fresh to make the whole move slower or faster
        3. change draft.json
        4. questi sheet --draft --move X    look at it. Add --close, --from, --to, --views for details
           questi check --draft --move X    mistakes, and good parts you changed by accident
           repeat 3 and 4 until it does what the user asked for
        5. questi save --move X --by "your name and model" --changes "what is different"
        6. questi reply N "what you changed" --move X       for every comment, saying what you did about it
        Never close comments and never edit other files. Do not touch what the user marked as good.

        THE FILE
        {
          "length": 0.7,
          "floor": -3.05,
          "stretches": [ { "name": "hit", "from": 0.25, "to": 0.4 } ],
          "delays": { "RightHand": 0.02 },
          "poses": [
            { "at": 0, "name": "ready", "parts": {
              "UpperTorso": { "bend": 5, "twist": -10 },
              "RightUpperArm": { "bend": 40, "side": 25 },
              "RightLowerArm": { "bend": 60 }
            } },
            { "at": 0.2, "name": "wind-up", "parts": { "RightUpperArm": { "bend": 150, "side": 40, "twist": 20 } } },
            { "at": 0.3, "name": "hit", "ease": "accelerate", "parts": { "RightUpperArm": { "bend": 70, "side": -20 } } },
            { "at": 0.7, "like": "ready" }
          ]
        }

        length      seconds
        floor       height of the floor from the middle of the body, leave it out when the body is in the air
        stretches   named parts of the time, shown to the user on the playback bar
        delays      seconds a part follows behind, 0.01 to 0.04 makes hands and head trail naturally
        poses       in order of time. A part moves through its poses in one flowing curve. It slows down only
                    where it turns around. A part that a pose does not name just keeps moving to its next pose.
          name      a name to use again with "like"
          like      copies all parts of an earlier pose. Parts written here as well replace the copied ones
          mirror    true swaps left and right of the copied pose
          ease      the way INTO this pose: smooth (normal), linear, accelerate (arrives at full speed, for hits),
                    decelerate (shoots off and settles)

        THE ANGLES, in degrees, all 0 when the body stands straight with hanging arms
          bend      plus is forward for every part. An elbow bends with plus, a knee with minus.
                    A torso or head with plus leans or nods forward. A foot with plus lifts its toes.
          side      plus is away from the body for arms and legs, and to its own left for torso and head
          twist     around the length of the part. Plus is inward for arms and legs, to its own left for torso and head
          move      [right, up, forward] shifts the part. Use it on LowerTorso to move the whole body
        Every part turns together with the part it hangs on. LowerTorso carries everything, UpperTorso carries arms and head.
        A part written in a pose with only "bend" has side 0 and twist 0 there.

        WHAT MAKES IT LOOK ALIVE
          - The body leads: hips, then chest, then arm, then hand. Start them a few hundredths of a second apart.
          - A hit needs a wind-up the other way before it, and a follow-through after it.
          - Contrast in speed: slow into the wind-up, fast through the hit, a short hold, then a calm return.
          - Move everything a little. A still chest, head or other arm looks dead.
          - When the hips turn or sink, bend the legs again so the feet stay where they were. questi check shows sliding.
          - Two poses that differ by more than about 60 degrees in one frame look like a jump.
        """;
}
