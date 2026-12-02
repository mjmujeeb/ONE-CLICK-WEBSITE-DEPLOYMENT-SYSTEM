using OneClickDeploy.Core;

namespace OneClickDeploy.Web;

public class DeployOptions
{
    public string DefaultMode { get; set; } = "Simulate";
    public string[] AllowedModes { get; set; } = ["Simulate"];
    public string ScriptsDirectory { get; set; } = "../../scripts";
    public string TerraformDirectory { get; set; } = "../../terraform";
    public int IisBasePort { get; set; } = 8081;
    public string IisSitesRoot { get; set; } = @"C:\inetpub\oneclick-sites";
    public string AwsRegion { get; set; } = "us-east-1";
    public string S3Bucket { get; set; } = "";
    public string KeyPairName { get; set; } = "";
    public string[] AllowedInstanceTypes { get; set; } = ["t3.micro"];
}

public record DeployJob(
    long Id, string SiteName, string ZipPath, DeploymentMode Mode, string BaseUrl, string InstanceType);

/// <summary>Runs deployments one at a time in the background and records status + logs in the DB.</summary>
public class DeploymentService
{
    private readonly Db _db;
    private readonly DeployOptions _opt;
    private readonly string _dataDir;
    private readonly string _contentRoot;
    private readonly DeploymentManager _manager = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogger<DeploymentService> _logger;

    public DeploymentService(Db db, DeployOptions opt, string dataDir, string contentRoot, ILogger<DeploymentService> logger)
    {
        _db = db; _opt = opt; _dataDir = dataDir; _contentRoot = contentRoot; _logger = logger;
    }

    public string SitesRoot => Path.Combine(_dataDir, "sites");

    private DeploymentRequest BuildRequest(DeployJob job) => new()
    {
        SiteName = job.SiteName,
        ZipPath = job.ZipPath,
        Mode = job.Mode,
        SitesRoot = SitesRoot,
        PublicBaseUrl = job.BaseUrl,
        ScriptsDirectory = Path.GetFullPath(_opt.ScriptsDirectory, _contentRoot),
        IisBasePort = _opt.IisBasePort,
        IisSitesRoot = _opt.IisSitesRoot,
        TerraformDirectory = Path.GetFullPath(_opt.TerraformDirectory, _contentRoot),
        TerraformWorkRoot = Path.Combine(_dataDir, "terraform-work"),
        AwsRegion = _opt.AwsRegion,
        S3Bucket = _opt.S3Bucket,
        KeyPairName = _opt.KeyPairName,
        InstanceType = job.InstanceType
    };

    public void Enqueue(DeployJob job) => _ = Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try
        {
            _db.SetRunning(job.Id);
            void Log(string line) => _db.AppendLog(job.Id, $"[{DateTime.Now:HH:mm:ss}] {line}");
            var res = _manager.Deploy(BuildRequest(job), Log);
            _db.Finish(job.Id, res.Success, string.IsNullOrEmpty(res.Url) ? null : res.Url,
                res.Message, res.WebServer, res.HostingPlatform);
            Log(res.Success ? "DEPLOYMENT SUCCESSFUL" : "DEPLOYMENT FAILED: " + res.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Deployment {Id} crashed", job.Id);
            _db.AppendLog(job.Id, "UNEXPECTED ERROR: " + ex.Message);
            _db.Finish(job.Id, false, null, ex.Message, null, null);
        }
        finally { _gate.Release(); }
    });

    public bool Remove(DeployJob job, Action<string> log)
    {
        _gate.Wait();
        try { return _manager.Remove(BuildRequest(job), log); }
        finally { _gate.Release(); }
    }
}
