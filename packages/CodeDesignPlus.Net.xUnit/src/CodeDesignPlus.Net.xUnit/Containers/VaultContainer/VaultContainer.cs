namespace CodeDesignPlus.Net.xUnit.Containers.VaultContainer;

/// <summary>
/// Represents a Docker container for SQL Server, managed using Docker Compose.
/// </summary>
public class VaultContainer : DockerCompose
{
    public VaultCredentials Credentials { get; private set; }

    private readonly string id = Guid.NewGuid().ToString("N");

    /// <summary>
    /// How long to wait for Vault to finish the configuration script before failing.
    /// </summary>
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromMinutes(3);

    public VaultContainer() : base()
    {

    }

    /// <summary>
    /// Builds the Docker Compose service configuration for the SQL Server container.
    /// </summary>
    /// <returns>An <see cref="ICompositeService"/> representing the Docker Compose service.</returns>
    protected override ICompositeService Build()
    {
        var root = Path.Combine(Directory.GetCurrentDirectory(), "Containers", "VaultContainer");
        var file = Path.Combine(root, "docker-compose.yml");

        PrepareSharedFolders(root);

        var dockerCompose = new DockerComposeConfig
        {
            ComposeFilePath = [file],
            ForceRecreate = true,
            RemoveOrphans = true,
            StopOnDispose = true,
            AlternativeServiceName = "vault_" + this.id,
            EnvironmentNameValue = new Dictionary<string, string>
            {
                { "FILE_CREDENTIAL", this.id },
            },
            ComposeVersion = ComposeVersion.V2,
        };

        this.EnableGetPort = true;
        this.InternalPort = 8200;
        this.ContainerName = $"vault";

        var compose = new DockerComposeCompositeService(base.DockerHost, dockerCompose);

        return compose;
    }

    protected override void OnContainerInitialized()
    {
        var configFolder = Path.Combine(Directory.GetCurrentDirectory(), "Containers", "VaultContainer", "shared", "vault-config");
        var readyPath = Path.Combine(configFolder, $"{this.id}-ready");
        var filePath = Path.Combine(configFolder, $"{this.id}-credentials.json");

        // config.sh touches the ready file once every step has run (secrets, database and RabbitMQ included),
        // so the tests start when Vault is fully configured instead of after a fixed delay.
        var deadline = DateTime.UtcNow + ReadyTimeout;

        while (!File.Exists(readyPath) && DateTime.UtcNow < deadline)
            Thread.Sleep(1000);

        if (!File.Exists(readyPath))
            throw new TimeoutException($"Vault did not finish its configuration within {ReadyTimeout.TotalSeconds} seconds. Expected file: {readyPath}");

        if (!File.Exists(filePath))
            throw new FileNotFoundException("The file with the credentials was not found.", filePath);

        string json = File.ReadAllText(filePath);
        this.Credentials = JsonSerializer.Deserialize<VaultCredentials>(json);
    }

    /// <summary>
    /// Creates the folders shared with the container and lets the container user write to them.
    /// </summary>
    /// <remarks>
    /// The Vault image runs as a non-root user (uid 100). On Linux the bind-mounted folders belong to the user
    /// running the tests, or to root when Docker creates them, so the container could not write the credentials
    /// file. Docker Desktop on Windows does not enforce these permissions, which is why it only failed on Linux.
    /// </remarks>
    /// <param name="root">The folder that holds the docker-compose file.</param>
    private static void PrepareSharedFolders(string root)
    {
        foreach (var name in new[] { "vault-config", "vault-data" })
        {
            var path = Path.Combine(root, "shared", name);

            Directory.CreateDirectory(path);

            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
        }
    }
}


public class VaultCredentials
{
    [Newtonsoft.Json.JsonProperty("role_id")]
    public string RoleId { get; set; }
    [Newtonsoft.Json.JsonProperty("secret_id")]
    public string SecretId { get; set; }
}

