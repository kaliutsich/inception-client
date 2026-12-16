using System.Net.Http.Json;
using System.Text.Json;
using Google;

var root=Path.GetFullPath(Environment.GetEnvironmentVariable("INCEPTION_DATA_DIR")??"data");
if(args.Contains("--authorize-drive")){await DriveFiles.Authorize(root);return;}
var builder=WebApplication.CreateBuilder(args);
var local=Path.Combine(root,"client");Directory.CreateDirectory(local);
builder.Configuration.AddJsonFile(Path.Combine(local,"settings.json"),optional:true,reloadOnChange:true);
builder.Configuration.AddEnvironmentVariables();
builder.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=DiscoveryApi.MaxBytes);
builder.Services.AddSingleton(new DriveFiles(root));
builder.Services.AddSingleton<FileTransfers>();
builder.Services.AddHttpClient<DiscoveryApi>(c=>{c.Timeout=TimeSpan.FromMinutes(15);}).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false});
var app=builder.Build();
app.Use(async (ctx,next)=>{
    ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
    ctx.Response.Headers["Referrer-Policy"]="no-referrer";
    ctx.Response.Headers["Content-Security-Policy"]="default-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'";
    if(ctx.Request.Path.StartsWithSegments("/api")){
        ctx.Response.Headers.CacheControl="no-store";
        // Private network deployment: no Client API token. Reject cross-origin
        // browser mutations, while allowing same-origin UI and CLI requests.
        if(!HttpMethods.IsGet(ctx.Request.Method)&&!HttpMethods.IsHead(ctx.Request.Method)&&!HttpMethods.IsOptions(ctx.Request.Method)){
            var origin=ctx.Request.Headers["Origin"].ToString();
            if(!ExtensionCapture.Allowed(ctx.Request) && (string.Equals(ctx.Request.Headers["Sec-Fetch-Site"].ToString(),"cross-site",StringComparison.OrdinalIgnoreCase)||
               (origin.Length>0&&!string.Equals(origin,$"{ctx.Request.Scheme}://{ctx.Request.Host}",StringComparison.OrdinalIgnoreCase)))){
                ctx.Response.StatusCode=403;return;
            }
        }
    }
    try{await next(ctx);}catch(Exception ex) when(!ctx.Response.HasStarted&&!ctx.RequestAborted.IsCancellationRequested){
        var status=ex switch{UpstreamException e=>e.Status,ArgumentException or JsonException or InvalidDataException=>400,KeyNotFoundException=>404,InvalidOperationException=>409,GoogleApiException or HttpRequestException=>502,_=>500};
        app.Logger.LogWarning("Client operation failed: {Type} ({Status})",ex.GetType().Name,status);
        ctx.Response.StatusCode=status;
        await ctx.Response.WriteAsJsonAsync(new{error=status<500?ex.Message:"Operation failed. Check Client logs and configuration."});
    }
});
app.UseDefaultFiles();app.UseStaticFiles();
app.MapGet("/health",()=>new{service="Inception.Client",status="Healthy"});
app.MapGet("/api/vacancies",(int? limit,string? after,string? status,DiscoveryApi d,CancellationToken ct)=>{
    var pageSize=Math.Clamp(limit??51,1,101);
    var cursor=Uri.EscapeDataString(after??"");
    return d.Forward(HttpMethod.Get,$"/vacancies?limit={pageSize}&after={cursor}&status={Uri.EscapeDataString(status??"")}&summary=true",ct);
});
app.MapGet("/api/vacancies/{id}",(string id,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Get,"/vacancies/"+Uri.EscapeDataString(id),ct));
app.MapPost("/api/vacancies/{id}/status",(string id,VacancyStatusRequest input,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Post,"/vacancies/"+Uri.EscapeDataString(id)+"/status",ct,JsonContent.Create(input)));
app.MapGet("/api/statistics",(DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Get,"/statistics",ct));
app.MapGet("/api/queues/lengths",(DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Get,"/queues/lengths",ct));
app.MapGet("/api/workers",(DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Get,"/workers",ct));
app.MapPost("/api/workers/start",(WorkerRequest input,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Post,"/workers/start",ct,JsonContent.Create(input)));
app.MapPost("/api/workers/{id}/stop",(string id,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Post,"/workers/"+Uri.EscapeDataString(id)+"/stop",ct));
app.MapPost("/api/urls",(SeedRequest input,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Post,"/urls",ct,JsonContent.Create(input)));
app.MapGet("/api/trace",(DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Get,"/trace/vacancy/files",ct));
app.MapGet("/api/trace/download",async (string id,DiscoveryApi d,CancellationToken ct)=>Results.File(await d.GetBytes(DiscoveryApi.Query("/trace/vacancy/download",id),ct),"application/x-ndjson",Path.GetFileName(id)));
app.MapDelete("/api/trace",(string id,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Delete,DiscoveryApi.Query("/trace/vacancy/files",id),ct));
app.MapPost("/api/trace/move",(FileRequest input,DiscoveryApi d,DriveFiles drive,FileTransfers transfers,CancellationToken ct)=>transfers.Run("trace:"+input.Id,async ()=>{
    var data=await d.GetBytes(DiscoveryApi.Query("/trace/vacancy/download",input.Id)+"&closed=true",ct);
    var result=await drive.UploadTrace(input.Id.Replace('/','_'),data,ct);
    await d.GetBytes(DiscoveryApi.Query("/trace/vacancy/files",input.Id),ct,HttpMethod.Delete);
    return Results.Ok(new{moved=true,driveId=result});
},ct));
app.MapGet("/api/training",(DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Get,"/training/files",ct));
app.MapGet("/api/training/download",async (string id,DiscoveryApi d,CancellationToken ct)=>Results.File(await d.GetBytes(DiscoveryApi.Query("/training/files/download",id),ct),"application/json",Path.GetFileName(id)));
app.MapDelete("/api/training",(string id,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Delete,DiscoveryApi.Query("/training/files",id),ct));
app.MapPost("/api/training/merge",(TrainingMergeRequest input,DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Post,"/training/files/merge",ct,JsonContent.Create(input)));
app.MapPost("/api/training/upload",async (HttpRequest request,DiscoveryApi d,CancellationToken ct)=>{
    var content=await DiscoveryApi.ReadBounded(request.Body,ct);
    return Results.Bytes(await d.Import(content,ct),"application/json");
});
app.MapPost("/api/extension/upload",(HttpRequest request,string? batchId,DriveFiles drive,FileTransfers transfers,CancellationToken ct)=>ExtensionCapture.Upload(request,batchId,drive,transfers,ct));
app.MapGet("/api/drive/output",(DriveFiles drive,CancellationToken ct)=>drive.Output(ct));
app.MapPost("/api/drive/import",(FileRequest input,DiscoveryApi d,DriveFiles drive,FileTransfers transfers,CancellationToken ct)=>transfers.Run("drive:"+input.Id,async ()=>{
    var downloaded=await drive.DownloadOutput(input.Id,ct);
    var imported=await d.Import(downloaded.Bytes,ct);
    // Strict import still rejects unconfirmed/invalid labels before persisting.
    // Confirmed empty-text rows are skipped; the recoverable source goes to Trash
    // only if at least one usable record has been persisted.
    using var json=JsonDocument.Parse(imported);
    if(json.RootElement.GetProperty("count").GetInt32()<=0)throw new ArgumentException("No usable training records (empty text); Drive file retained.");
    await drive.TrashOutput(input.Id,downloaded.Version,ct);
    return Results.Bytes(imported,"application/json");
},ct));
app.MapGet("/api/model",(DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Get,"/training/model",ct));
app.MapPost("/api/model/train",(DiscoveryApi d,CancellationToken ct)=>d.Forward(HttpMethod.Post,"/training/train",ct));
app.Run();
internal record VacancyStatusRequest(string Status,string? ExpectedStatus=null);
internal record WorkerRequest(string Crawler,bool Trace=false);
internal record SeedRequest(string Url,string Crawler="General",bool Refresh=false);
internal record FileRequest(string Id);
internal record TrainingMergeRequest(string[] Ids);

// Allow independent transfers while bounding memory usage (up to two active files).
internal sealed class FileTransfers
{
    private readonly SemaphoreSlim slots=new(2,2);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> active=new(StringComparer.Ordinal);
    public async Task<IResult> Run(string key,Func<Task<IResult>> work,CancellationToken ct)
    {
        if(!active.TryAdd(key,0))throw new InvalidOperationException("This file is already being moved.");
        bool acquired=false;
        try{await slots.WaitAsync(ct);acquired=true;return await work();}
        finally{if(acquired)slots.Release();active.TryRemove(key,out _);}
    }
}
