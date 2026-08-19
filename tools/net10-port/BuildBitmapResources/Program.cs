// Regenerates SharpDevelop's BitmapResources bundle in a format .NET 10 can read.
//
// The original bundle was produced by src/Tools/ResourceAssembler ("resasm"), which
// stored each icon as a BinaryFormatter-serialized System.Drawing.Bitmap. BinaryFormatter
// was removed in .NET 9+, so reading that file now throws:
//
//     NotSupportedException: BinaryFormatter serialization and deserialization are
//     disabled within this application.
//
// which surfaces as "Resource not found : PadIcons.FileBrowser" while the workbench
// builds its main menu - i.e. every icon in the IDE is unreadable.
//
// This tool reads the same source-of-truth listing (BitmapResources.res: lines of
// "ResourceName = Relative\Path\Image.png", '#' comments) and writes a .resources file
// whose values are the raw PNG bytes. Byte arrays are a primitive resource type, so no
// serializer is involved on read. ResourceService decodes them on demand.
//
// Usage: BuildBitmapResources <BitmapResources.res> <output.resources>
using System;
using System.Collections.Generic;
using System.IO;
using System.Resources;

internal static class Program
{
	private static int Main(string[] args)
	{
		if (args.Length != 2) {
			Console.Error.WriteLine("usage: BuildBitmapResources <BitmapResources.res> <output.resources>");
			return 1;
		}

		string resFile = Path.GetFullPath(args[0]);
		string outFile = Path.GetFullPath(args[1]);
		string baseDir = Path.GetDirectoryName(resFile);

		if (!File.Exists(resFile)) {
			Console.Error.WriteLine("input listing not found: " + resFile);
			return 1;
		}

		var entries = new List<KeyValuePair<string, string>>();
		var missing = new List<string>();

		foreach (string rawLine in File.ReadAllLines(resFile)) {
			string line = rawLine.Trim();
			if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
				continue;

			int eq = line.IndexOf('=');
			if (eq < 0) {
				Console.Error.WriteLine("skipping malformed line: " + line);
				continue;
			}

			string name = line.Substring(0, eq).Trim();
			string relative = line.Substring(eq + 1).Trim().Replace('\\', Path.DirectorySeparatorChar);
			if (name.Length == 0 || relative.Length == 0)
				continue;

			string full = Path.Combine(baseDir, relative);
			if (!File.Exists(full)) {
				missing.Add(name + " -> " + relative);
				continue;
			}
			entries.Add(new KeyValuePair<string, string>(name, full));
		}

		Directory.CreateDirectory(Path.GetDirectoryName(outFile));
		int written = 0;
		using (var writer = new ResourceWriter(outFile)) {
			foreach (var e in entries) {
				writer.AddResource(e.Key, File.ReadAllBytes(e.Value));
				written++;
			}
			writer.Generate();
		}

		Console.WriteLine("wrote {0} resources -> {1}", written, outFile);
		if (missing.Count > 0) {
			Console.WriteLine("WARNING: {0} entries had no image file:", missing.Count);
			foreach (string m in missing)
				Console.WriteLine("  " + m);
		}
		return 0;
	}
}
