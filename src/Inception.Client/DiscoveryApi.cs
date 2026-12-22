using System.Net.Http.Headers;
using System.Text.Json;

internal sealed class UpstreamException(int status,string message):Exception(message){public int Status=>status;}
internal sealed class DiscoveryApi(HttpClient http,IConfiguration config)
{
    public const int MaxBytes=128*1024*1024;
    public static string Query(string path,string id)=>path+"?id="+Uri.EscapeDataString(id);
    private async Task<HttpResponseMessage> Send(HttpMethod method,string path,HttpContent? content,CancellationToken ct)
    {
        var baseUrl=config["Discovery:BaseUrl"]??"http://127.0.0.1:8081";
        using var request=new HttpRequestMessage(method,baseUrl.TrimEnd('/')+path){Content=content};
        if(config["Discovery:ApiToken"] is {Length:>0} token)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        return await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
    }
    public static async Task<byte[]> ReadBounded(Stream stream,CancellationToken ct)
    {
        using var result=new MemoryStream();var buffer=new byte[65536];int n;
        while((n=await stream.ReadAsync(buffer,ct))>0){if(result.Length+n>MaxBytes)throw new ArgumentException("File exceeds 128 MiB transfer limit.");result.Write(buffer,0,n);}return result.ToArray();
    }
    private static async Task CheckSuccess(HttpResponseMessage response,CancellationToken ct)
    {
        if(response.IsSuccessStatusCode)return;
        var message="Discovery returned HTTP "+(int)response.StatusCode;
        try{using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));message=body.RootElement.GetProperty("error").GetString()??message;}catch(JsonException){}catch(KeyNotFoundException){}
        throw new UpstreamException((int)response.StatusCode,message);
    }
    public async Task<byte[]> GetBytes(string path,CancellationToken ct,HttpMethod? method=null,HttpContent? content=null)
    {
        using var response=await Send(method??HttpMethod.Get,path,content,ct);
        await CheckSuccess(response,ct);
        using var stream=await response.Content.ReadAsStreamAsync(ct);return await ReadBounded(stream,ct);
    }
    public async Task<IResult> DownloadTraining(string id,HttpContext context,CancellationToken ct)
    {
        var response=await Send(HttpMethod.Get,Query("/training/files/download",id),null,ct);
        try
        {
            await CheckSuccess(response,ct);
            var length=response.Content.Headers.ContentLength;
            if(length>MaxBytes)throw new ArgumentException("File exceeds 128 MiB transfer limit.");
            var stream=await response.Content.ReadAsStreamAsync(ct);
            // The upstream response must survive until ASP.NET finishes copying.
            // Register disposal even if the caller disconnects before execution.
            context.Response.RegisterForDispose(response);
            if(length.HasValue)context.Response.ContentLength=length.Value;
            return Results.Stream(async destination=>{
                var buffer=new byte[65536];long transferred=0;int n;
                while((n=await stream.ReadAsync(buffer,ct))>0)
                {
                    transferred+=n;
                    if(transferred>MaxBytes)throw new IOException("Upstream training file exceeds transfer limit.");
                    await destination.WriteAsync(buffer.AsMemory(0,n),ct);
                }
                if(length.HasValue&&transferred!=length.Value)throw new IOException("Incomplete upstream training download.");
            },"application/json",Path.GetFileName(id));
        }
        catch{response.Dispose();throw;}
    }
    public async Task<IResult> Forward(HttpMethod method,string path,CancellationToken ct,HttpContent? content=null)=>Results.Bytes(await GetBytes(path,ct,method,content),"application/json");
    public Task<byte[]> Import(byte[] data,CancellationToken ct)
    {
        // Detect JSON array or NDJSON, independent of browser-supplied MIME type.
        var first=0;if(data.Length>=3&&data[0]==239&&data[1]==187&&data[2]==191)first=3;
        while(first<data.Length&&char.IsWhiteSpace((char)data[first]))first++;
        if(first==data.Length)throw new ArgumentException("Empty training file.");
        var offset=data.Length>=3&&data[0]==239&&data[1]==187&&data[2]==191?3:0;
        var content=new ByteArrayContent(data,offset,data.Length-offset);
        content.Headers.ContentType=new MediaTypeHeaderValue(data[first]=='['?"application/json":"application/x-ndjson");
        return GetBytes("/training/documents/import?requireConfirmed=true",ct,HttpMethod.Post,content);
    }
}
