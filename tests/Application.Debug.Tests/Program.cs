using System.Text;
using System.Text.Json;
using BoardGame.AppRuntime;
using BoardGame.Kernel;

static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
static async Task Expect<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new Exception("Expected "+typeof(T).Name);
}
static ApplicationDebugStart Message(SortedDictionary<string,byte[]> files)
{
    var startup=new RuntimeStartup(1,"sample","1",[]);
    var payload=new ContentPayload("probe",1,JsonSerializer.SerializeToElement(new { title="预览",value=42 }));
    return new(1,new("application-content",1,null,new(1,startup,"entry.json",new()),payload,files,"identity"));
}

var small=Message(new() { ["test.dat"]=[0,1,200] });
var json=JsonSerializer.Serialize(small,ApplicationDebugProtocol.Json);
using var fragmented=new Fragmented(Encoding.UTF8.GetBytes(json+"\r\nstep\npause\r\nstop\n"));
var reader=new ApplicationDebugPipe(fragmented);
Check((await reader.ReadStart()).Content.Files["test.dat"][2]==200,"API 1 / fragmented start");
Check(await reader.ReadCommand()=="step" && await reader.ReadCommand()=="pause" &&
    await reader.ReadCommand()=="stop","CRLF and pipelined commands");
await Expect<EndOfStreamException>(()=>reader.ReadCommand());
using var legacy=new MemoryStream();
await new ApplicationDebugPipe(legacy).WriteStart(small);
Check(Encoding.UTF8.GetString(legacy.ToArray())==json+"\n","API 1 wire format changed");
using var truncated=new MemoryStream(Encoding.UTF8.GetBytes(json));
await Expect<EndOfStreamException>(()=>new ApplicationDebugPipe(truncated).ReadStart());
using var limited=new MemoryStream();
await Expect<InvalidDataException>(()=>new ApplicationDebugPipe(limited,32).WriteStart(small));
legacy.Position=0;
await Expect<InvalidDataException>(()=>new ApplicationDebugPipe(legacy,32).ReadStart());
using var cancelled=new CancellationTokenSource();
cancelled.Cancel();
await Expect<OperationCanceledException>(()=>reader.ReadCommand(cancelled.Token));

var bytes=new byte[25*1024*1024];
new Random(17).NextBytes(bytes);
using var large=new MemoryStream(72*1024*1024);
await new ApplicationDebugPipe(large).WriteStart(Message(new() { ["part1"]=bytes,["part2"]=bytes }));
Check(large.Length>ApplicationDebugProtocol.MaxLine,"Expected an oversized legacy frame");
await large.WriteAsync("status\n"u8.ToArray());
large.Position=0;
var channel=new ApplicationDebugPipe(large);
var restored=await channel.ReadStart();
Check(restored.Content.Files.Count==2 && restored.Content.Files.Values.All(file=>file.AsSpan().SequenceEqual(bytes)),
    "Large frame corrupted");
Check(await channel.ReadCommand()=="status","Command after large frame");
Console.WriteLine("PASS API 1, fragmented input, coalesced commands, truncated frames, bounds, cancellation, 50 MiB binary round trip");

sealed class Fragmented(byte[] content) : MemoryStream(content)
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellation=default) =>
        base.ReadAsync(buffer[..Math.Min(13,buffer.Length)],cancellation);
}
