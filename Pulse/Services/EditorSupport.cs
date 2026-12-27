using System;
using System.IO;
using System.Reflection;

namespace Pulse.Services;

internal static class EditorSupport
{
    private const string Resource = "Pulse.types.pulse.d.ts";

    private const string JsConfig = @"{
  // Written by Pulse for editor autocomplete; edit freely, it is not overwritten.
  // Add `// @ts-check` at the top of a file to also get errors for wrong names and argument types.
  ""compilerOptions"": {
    ""allowJs"": true,
    ""checkJs"": false,
    ""noEmit"": true,
    ""target"": ""ES2022"",
    ""lib"": [""ES2022""],
    ""module"": ""commonjs"",
    ""moduleDetection"": ""force"",
    ""types"": []
  },
  ""include"": [""mods/**/*.js"", ""scripts/**/*.js"", ""types/*.d.ts""]
}
";

    public static void Write(string dataDir)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource);
            if (stream == null) return;
            using var reader = new StreamReader(stream);
            var types = reader.ReadToEnd();

            var typesDir = Path.Combine(dataDir, "types");
            Directory.CreateDirectory(typesDir);
            var typesFile = Path.Combine(typesDir, "pulse.d.ts");
            if (!File.Exists(typesFile) || File.ReadAllText(typesFile) != types) File.WriteAllText(typesFile, types);

            var config = Path.Combine(dataDir, "jsconfig.json");
            if (!File.Exists(config)) File.WriteAllText(config, JsConfig);
        }
        catch (Exception e)
        {
            Plugin.Log.Warn($"Couldn't write the editor type declarations (autocomplete only; mods are unaffected): {e.Message}");
        }
    }
}
