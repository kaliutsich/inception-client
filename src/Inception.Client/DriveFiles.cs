using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Download;
using Google.Apis.Services;
using Google.Apis.Upload;
using Google.Apis.Util.Store;
using System.Security.Cryptography;
using DriveFile=Google.Apis.Drive.v3.Data.File;

internal sealed class DriveFiles(string root)
{
    private const string User="inception";
    private const string FolderMime="application/vnd.google-apps.folder";
    private static readonly string[] Scopes=[DriveService.Scope.Drive];
    private const string Fields="id,name,mimeType,size,md5Checksum,version,parents,trashed";
    private readonly SemaphoreSlim gate=new(1,1); // service initialization and folder creation only
    private string DirectoryPath=>Path.Combine(root,"google-drive");
    private DriveService? service;
    public static async Task Authorize(string root)
    {
        var dir=Path.Combine(root,"google-drive");
        using var stream=File.OpenRead(Path.Combine(dir,"credentials.json"));
        var credential=await GoogleWebAuthorizationBroker.AuthorizeAsync(GoogleClientSecrets.FromStream(stream).Secrets,Scopes,User,CancellationToken.None,new FileDataStore(Path.Combine(dir,"tokens"),true));
        if(string.IsNullOrEmpty(credential.Token.RefreshToken))throw new InvalidOperationException("Missing refresh token. Revoke previous consent and authorize again.");
        Console.WriteLine("Google Drive token saved in "+Path.Combine(dir,"tokens"));
    }
    private async Task<DriveService> Service(CancellationToken ct)
    {
        await gate.WaitAsync(ct);try{
        if(service!=null)return service;
        var credentials=Path.Combine(DirectoryPath,"credentials.json");
        if(!File.Exists(credentials))throw new InvalidOperationException("Google Drive credentials not configured.");
        using var stream=File.OpenRead(credentials);
        var store=new FileDataStore(Path.Combine(DirectoryPath,"tokens"),true);
        var token=await store.GetAsync<TokenResponse>(User);
        if(string.IsNullOrEmpty(token?.RefreshToken))throw new InvalidOperationException("Authorize Google Drive on Windows and copy the tokens folder.");
        var flow=new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer{ClientSecrets=GoogleClientSecrets.FromStream(stream).Secrets,Scopes=Scopes,DataStore=store});
        return service=new DriveService(new BaseClientService.Initializer{HttpClientInitializer=new UserCredential(flow,User,token),ApplicationName="Inception.Client"});
        }finally{gate.Release();}
    }
    private static string Escape(string value)=>value.Replace("\\","\\\\").Replace("'","\\'");
    private static async Task<List<DriveFile>> List(DriveService drive,string query,CancellationToken ct)
    {
        var result=new List<DriveFile>();var request=drive.Files.List();request.Q=query+" and trashed = false";request.Fields="nextPageToken,files("+Fields+")";request.PageSize=1000;
        do{var page=await request.ExecuteAsync(ct);if(page.Files!=null)result.AddRange(page.Files);request.PageToken=page.NextPageToken;}while(!string.IsNullOrEmpty(request.PageToken));return result;
    }
    private static async Task<string?> Folder(DriveService drive,string parent,string name,bool create,CancellationToken ct)
    {
        var matches=await List(drive,$"'{Escape(parent)}' in parents and name = '{Escape(name)}' and mimeType = '{FolderMime}'",ct);
        if(matches.Count>1)throw new InvalidOperationException("Duplicate Google Drive folder: "+name);
        if(matches.Count==1)return matches[0].Id;if(!create)return null;
        var req=drive.Files.Create(new DriveFile{Name=name,MimeType=FolderMime,Parents=[parent]});req.Fields="id";return (await req.ExecuteAsync(ct)).Id;
    }
    private static async Task<string?> Target(DriveService drive,string name,bool create,CancellationToken ct)
    {var parent=await Folder(drive,"root","inception",create,ct);return parent==null?null:await Folder(drive,parent,name,create,ct);}
    private async Task<string> InputFolder(DriveService drive,CancellationToken ct)
    {await gate.WaitAsync(ct);try{return (await Target(drive,"input",true,ct))!;}finally{gate.Release();}}
    private static bool IsTraining(DriveFile f)=>f.MimeType!=FolderMime && !f.MimeType.StartsWith("application/vnd.google-apps.",StringComparison.Ordinal) && (f.Name.EndsWith(".json",StringComparison.OrdinalIgnoreCase)||f.Name.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase)||f.Name.EndsWith(".ndjson",StringComparison.OrdinalIgnoreCase));
    private static async Task<DriveFile> Get(DriveService d,string id,CancellationToken ct){var req=d.Files.Get(id);req.Fields=Fields;return await req.ExecuteAsync(ct);}
    private static async Task<DriveFile> OutputFile(DriveService d,string id,CancellationToken ct)
    {var parent=await Target(d,"output",false,ct);if(parent==null)throw new KeyNotFoundException("Drive output folder not found.");var f=await Get(d,id,ct);if(f.Trashed==true||f.Parents?.Contains(parent)!=true||!IsTraining(f))throw new ArgumentException("File must be a JSON/NDJSON document in inception/output.");return f;}
    public async Task<object> Output(CancellationToken ct)
    {var d=await Service(ct);var parent=await Target(d,"output",false,ct);if(parent==null)return Array.Empty<object>();return (await List(d,$"'{Escape(parent)}' in parents",ct)).Where(IsTraining).Select(f=>new{id=f.Id,name=f.Name,bytes=f.Size}).ToArray();}
    public async Task<string> UploadTrace(string name,byte[] bytes,CancellationToken ct)
    {
        var d=await Service(ct);var folder=await InputFolder(d,ct);var hash=Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
            // Retry safely if upload succeeded but local deletion did not.
            var existing=await List(d,$"'{Escape(folder)}' in parents and name = '{Escape(name)}'",ct);
            var same=existing.FirstOrDefault(f=>f.Md5Checksum==hash&&f.Size==bytes.LongLength);if(same!=null)return same.Id;
            if(existing.Count>0)throw new InvalidOperationException("Drive already has a different file with that name.");
            using var stream=new MemoryStream(bytes,writable:false);var req=d.Files.Create(new DriveFile{Name=name,Parents=[folder]},stream,"application/x-ndjson");req.Fields=Fields;
            var progress=await req.UploadAsync(ct);if(progress.Status!=UploadStatus.Completed)throw new InvalidOperationException("Drive upload failed; local file retained.");
            var saved=req.ResponseBody;if(saved==null||saved.Size!=bytes.LongLength||saved.Md5Checksum!=hash)throw new InvalidOperationException("Drive checksum verification failed; local file retained.");return saved.Id;
    }
    public async Task<(byte[] Bytes,long? Version)> DownloadOutput(string id,CancellationToken ct)
    {
        var d=await Service(ct);var f=await OutputFile(d,id,ct);if(f.Size is null or <=0 || f.Size>DiscoveryApi.MaxBytes)throw new ArgumentException("Drive file is empty or exceeds 128 MiB.");
            using var stream=new MemoryStream();var progress=await d.Files.Get(id).DownloadAsync(stream,ct);if(progress.Status!=DownloadStatus.Completed)throw new InvalidOperationException("Drive download failed.");
            var bytes=stream.ToArray();if(bytes.LongLength!=f.Size||!string.Equals(Convert.ToHexString(MD5.HashData(bytes)),f.Md5Checksum,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Drive download checksum mismatch.");return(bytes,f.Version);
    }
    public async Task TrashOutput(string id,long? version,CancellationToken ct)
    {var d=await Service(ct);var file=await OutputFile(d,id,ct);if(file.Version!=version)throw new InvalidOperationException("Drive file changed during import; source retained.");await d.Files.Update(new DriveFile{Trashed=true},id).ExecuteAsync(ct);}
}
