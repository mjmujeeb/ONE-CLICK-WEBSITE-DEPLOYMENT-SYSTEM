using System.IO.Compression;
using OneClickDeploy.Core;
using Xunit;

namespace OneClickDeploy.Tests;

public class CoreTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ocd_test_" + Guid.NewGuid().ToString("N"));

    public CoreTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { }
    }

    private string MakeZip(params (string Name, string Content)[] entries)
    {
        var path = Path.Combine(_tmp, Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var e = zip.CreateEntry(name);
            using var w = new StreamWriter(e.Open());
            w.Write(content);
        }
        return path;
    }

    // ---------------------------------------------------------------- validator

    [Fact]
    public void Accepts_index_at_root()
    {
        var v = new ZipValidator().Validate(MakeZip(("index.html", "<h1>hi</h1>"), ("css/a.css", "a{}"), ("js/a.js", "1")));
        Assert.True(v.IsValid);
        Assert.Equal("", v.RootPrefix);
        Assert.Equal(3, v.FileCount);
    }

    [Fact]
    public void Accepts_single_top_level_folder()
    {
        var v = new ZipValidator().Validate(MakeZip(("MyPortfolio/index.html", "x"), ("MyPortfolio/style.css", "x")));
        Assert.True(v.IsValid);
        Assert.Equal("MyPortfolio/", v.RootPrefix);
    }

    [Fact]
    public void Rejects_missing_index()
    {
        var v = new ZipValidator().Validate(MakeZip(("about.html", "x")));
        Assert.False(v.IsValid);
        Assert.Contains(v.Errors, e => e.Contains("index.html"));
    }

    [Theory]
    [InlineData("../evil.html")]
    [InlineData("a/../../evil.html")]
    [InlineData("/abs.html")]
    [InlineData("C:/windows/x.html")]
    public void Rejects_path_traversal(string badName)
    {
        var v = new ZipValidator().Validate(MakeZip(("index.html", "x"), (badName, "x")));
        Assert.False(v.IsValid);
    }

    [Theory]
    [InlineData("run.exe")]
    [InlineData("web.config")]
    [InlineData("shell.php")]
    [InlineData("deploy.ps1")]
    [InlineData("page.aspx")]
    public void Rejects_non_static_files(string name)
    {
        var v = new ZipValidator().Validate(MakeZip(("index.html", "x"), (name, "x")));
        Assert.False(v.IsValid);
    }

    [Fact]
    public void Rejects_non_zip_and_missing_files()
    {
        var notZip = Path.Combine(_tmp, "fake.zip");
        File.WriteAllText(notZip, "this is not a zip");
        Assert.False(new ZipValidator().Validate(notZip).IsValid);
        Assert.False(new ZipValidator().Validate(Path.Combine(_tmp, "missing.zip")).IsValid);
    }

    [Fact]
    public void Ignores_macos_metadata()
    {
        var v = new ZipValidator().Validate(MakeZip(("index.html", "x"), ("__MACOSX/._index.html", "x"), (".DS_Store", "x")));
        Assert.True(v.IsValid);
        Assert.Equal(1, v.FileCount);
    }

    [Fact]
    public void Extract_strips_root_prefix()
    {
        var zip = MakeZip(("Site/index.html", "home"), ("Site/css/s.css", "c"));
        var validator = new ZipValidator();
        var v = validator.Validate(zip);
        var dest = Path.Combine(_tmp, "out");
        Assert.Equal(2, validator.Extract(zip, dest, v.RootPrefix));
        Assert.Equal("home", File.ReadAllText(Path.Combine(dest, "index.html")));
        Assert.True(File.Exists(Path.Combine(dest, "css", "s.css")));
    }

    // ---------------------------------------------------------------- site names

    [Theory]
    [InlineData("My Portfolio", "my-portfolio")]
    [InlineData("  Hello__World.zip ", "hello-world-zip")]
    [InlineData("../../etc/passwd", "etcpasswd")]
    [InlineData("CON", "site-con")]
    [InlineData("!!!", "")]
    public void Sanitizes_site_names(string input, string expected) =>
        Assert.Equal(expected, SiteNameHelper.Sanitize(input));

    [Fact]
    public void Site_name_is_length_limited() =>
        Assert.True(SiteNameHelper.Sanitize(new string('a', 200)).Length <= 40);

    // ---------------------------------------------------------------- deployment manager (Simulate mode)

    [Fact]
    public void Simulate_deploy_publishes_files_and_returns_url()
    {
        var zip = MakeZip(("MyPortfolio/index.html", "<h1>portfolio</h1>"), ("MyPortfolio/app.js", "1"));
        var sites = Path.Combine(_tmp, "sites");
        var logs = new List<string>();

        var result = new DeploymentManager().Deploy(new DeploymentRequest
        {
            SiteName = "myportfolio",
            ZipPath = zip,
            Mode = DeploymentMode.Simulate,
            SitesRoot = sites,
            PublicBaseUrl = "http://localhost:5080/"
        }, logs.Add);

        Assert.True(result.Success, result.Message);
        Assert.Equal("http://localhost:5080/sites/myportfolio/", result.Url);
        Assert.True(File.Exists(Path.Combine(sites, "myportfolio", "index.html")));
        Assert.NotEmpty(logs);
    }

    [Fact]
    public void Redeploy_replaces_previous_files()
    {
        var sites = Path.Combine(_tmp, "sites");
        DeploymentResult Deploy(string file) => new DeploymentManager().Deploy(new DeploymentRequest
        {
            SiteName = "s", ZipPath = MakeZip(("index.html", "v"), (file, "x")),
            Mode = DeploymentMode.Simulate, SitesRoot = sites, PublicBaseUrl = "http://h"
        }, _ => { });

        Assert.True(Deploy("old.css").Success);
        Assert.True(Deploy("new.css").Success);
        Assert.False(File.Exists(Path.Combine(sites, "s", "old.css")));
        Assert.True(File.Exists(Path.Combine(sites, "s", "new.css")));
    }

    [Fact]
    public void Invalid_zip_fails_without_publishing()
    {
        var sites = Path.Combine(_tmp, "sites");
        var result = new DeploymentManager().Deploy(new DeploymentRequest
        {
            SiteName = "bad", ZipPath = MakeZip(("readme.txt", "x")),
            Mode = DeploymentMode.Simulate, SitesRoot = sites, PublicBaseUrl = "http://h"
        }, _ => { });

        Assert.False(result.Success);
        Assert.False(Directory.Exists(Path.Combine(sites, "bad")));
    }

    [Fact]
    public void Remove_deletes_simulated_site()
    {
        var sites = Path.Combine(_tmp, "sites");
        var req = new DeploymentRequest
        {
            SiteName = "gone", ZipPath = MakeZip(("index.html", "x")),
            Mode = DeploymentMode.Simulate, SitesRoot = sites, PublicBaseUrl = "http://h"
        };
        var m = new DeploymentManager();
        Assert.True(m.Deploy(req, _ => { }).Success);
        Assert.True(m.Remove(req, _ => { }));
        Assert.False(Directory.Exists(Path.Combine(sites, "gone")));
    }
}
