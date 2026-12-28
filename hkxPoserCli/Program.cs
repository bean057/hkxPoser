using System;
using System.IO;
using System.Text;

namespace hkxPoserCli
{
    /// hkxposer-cli: read and edit Skyrim .hkx animations from the command line (JSON in / out).
    /// Lives next to hkxPoser.exe and uses its bin\ (Havok tools) and resources\skeleton.bin.
    static class Program
    {
        const string Usage = @"hkxposer-cli - read and edit Skyrim SE .hkx animations (JSON output)

usage: hkxposer-cli <command> <file> [options]
  <file> is an .hkx animation, or an hkdump .bin

read
  info   <file>                                frames, duration, fps, tracks, loop gap, annotations
  bones  [--set all|body|<names>]              skeleton bones (index, name, short name, parent)
  pose   <file> [--frame N] [--set body|all|<names>] [--quat]
                                               one frame: summary + per-bone values
  track  <file> --bone <name> [--frames A-B] [--step K]
                                               one bone over time
  export <file> [--frames A-B] [--step K] [--set ...]
                                               many frames (use -o, it is large)
  diff   <file> [<file2>] --frame A [--frame2 B] [--set ...] [--min DEG]
                                               which bones change between two frames, biggest first
edit
  apply  <file> <edits.json> -o <out.hkx|out.bin> [--force]
                                               run edit operations, save the result
photo
  image-pose <photo> -o <out.hkx|out.bin> [--bbox x0,y0,x1,y1] [--pose auto|standing|kneeling|chair|ledge|floor|lying|prone]
         [--base <anim> [--base-frame N]] [--length 30] [--roll DEG] [--pitch DEG] [--no-fingers]
         [--work <folder>] [--keypoints <est.json>] [--env <sam3d folder>] [--force]
                                               static pose from a photo of a person (needs SAM 3D Body)
picture
  render <file> -o <out.png> [--frames 0,30,60 | A-B --step K] [--views front,side,top,back]
         [--ghost <file2> [--ghost-frame N]] [--labels] [--yaw DEG] [--cell PX] [--set ...]
                                               skeleton diagram: rows = frames, columns = views
  render <file> -o <out.png> --mesh [--frames ...] [--views front,side,back,<deg>]
                                               body mesh rendered by hkxPoser.exe (off screen)
         [--scene <file.scene.xml>] [--floor]  draw reference objects (walls, stools, furniture) / floor grid
props (reference objects for scenes)
  props list [--filter furniture,chair] [--data <game Data>]   vanilla meshes in the game's BSA archives
  props extract <meshes\path.nif>... [--force]  copy them to <exe>\data\props\
  props info <file.nif>                         size, shapes and furniture markers (sit / sleep / lean)
  props presets                                 built-in shapes: wall, stool, bar counter, ...

options
  -o, --out <path>     write the JSON (read commands) or the animation (apply) to a file
  --set                body (default: main body bones), all, or names: ""Head,LUar,R Hand""
  --frames             all | N | A-B | A-end
  --skeleton <path>    default: <exe folder>\resources\skeleton.bin
  --tools <folder>     folder with bin\hct.exe etc. (default: the exe folder)

bone names: full name ""NPC L UpperArm [LUar]"", code ""LUar"", short ""L UpperArm"", ""#18"",
or any part that matches one bone. Details and the edit operations: docs\cli.md
exit code: 0 ok, 1 error (message on stderr), 2 usage";

        static int Main(string[] argv)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Args args;
            try { args = new Args(argv); }
            catch (CliError e) { Console.Error.WriteLine("error: " + e.Message); return 2; }

            if (args.Command == null || args.Command == "help" || args.Flag("help"))
            {
                Console.WriteLine(Usage);
                return args.Command == null ? 2 : 0;
            }

            try
            {
                var ctx = new Context(args);
                bool isApply = args.Command == "apply" || args.Command == "render" || args.Command == "image-pose"; // their -o is the output file itself
                string outFile = isApply ? null : args.Get("out");
                object result;
                switch (args.Command)
                {
                    case "info": result = Commands.Info(ctx, args); break;
                    case "bones": result = Commands.BoneList(ctx, args); break;
                    case "pose": result = Commands.Pose(ctx, args); break;
                    case "track": result = Commands.Track(ctx, args); break;
                    case "export": result = Commands.Export(ctx, args); break;
                    case "diff": result = Commands.Diff(ctx, args); break;
                    case "apply": result = EditOps.Apply(ctx, args); break;
                    case "image-pose": result = ImagePoseCommand.Run(ctx, args); break;
                    case "render": result = Render.Run(ctx, args); break;
                    case "props": result = Props.Run(ctx, args); break;
                    default:
                        Console.Error.WriteLine("unknown command '" + args.Command + "' (hkxposer-cli help)");
                        return 2;
                }

                string json = Json.Write(result);
                if (outFile != null)
                {
                    File.WriteAllText(outFile, json, new UTF8Encoding(false));
                    Console.WriteLine(Json.Write(new JObj { { "written", Path.GetFullPath(outFile) }, { "bytes", json.Length } }));
                }
                else
                    Console.Write(json);
                return 0;
            }
            catch (CliError e)
            {
                Console.Error.WriteLine("error: " + e.Message);
                return 1;
            }
            catch (ArgumentException e) // range checks in AnimOps
            {
                Console.Error.WriteLine("error: " + e.Message);
                return 1;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("error: " + e);
                return 3;
            }
        }
    }
}
