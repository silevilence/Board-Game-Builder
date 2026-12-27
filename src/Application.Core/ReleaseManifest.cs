using System.Text.Json.Serialization;

namespace BoardGame.Runtime;

// Namespace retained for existing release-manifest consumers.
public sealed record ReleaseManifest(int Api,string Version,string Platform,SortedDictionary<string,string> Files,bool GuiEntry=false,bool EditorDebug=false,
    SortedDictionary<string,string>? RuntimePlugins=null,int RuntimeApi=1,string EntryPoint="Player.exe",int PackageFormat=2)
{
    // Existing releases expose Play.exe even when the packaged host has a different name.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseEntryPointOnly {get;init;}

    [JsonIgnore]
    public string Launcher=>UseEntryPointOnly?EntryPoint:"Play.exe";
}
