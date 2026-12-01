using OpenFga.Sdk.Client;
using OpenFga.Sdk.Client.Model;
using OpenFga.Sdk.Configuration;

namespace Unbreakable.Authorization;

public class PdpUnavailableException : Exception
{
    public PdpUnavailableException(Exception inner)
        : base("De PDP is niet bereikbaar.", inner)
    {
    }
}

public class Pdp
{
    public const string CanRead = "can_read";
    public const string CanDelete = "can_delete";

    private const string MessagePrefix = "message:";

    private readonly IConfiguration _configuration;
    private readonly ILogger<Pdp> _logger;
    private OpenFgaClient _client;

    public Pdp(IConfiguration configuration, ILogger<Pdp> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public int ListLimit => _configuration.GetValue("Fga:ListObjectsMax", 1000);

    private OpenFgaClient Client => _client ??= new OpenFgaClient(new ClientConfiguration
    {
        ApiUrl = _configuration["Fga:ApiUrl"],
        StoreId = _configuration["Fga:StoreId"],
        AuthorizationModelId = _configuration["Fga:ModelId"],
        Credentials = new Credentials
        {
            Method = CredentialsMethod.ApiToken,
            Config = new CredentialsConfig
            {
                ApiToken = _configuration["Fga:PresharedKey"]
            }
        }
    });

    private static string User(string sub) => "user:" + sub;

    private static string Message(Guid id) => MessagePrefix + id.ToString("D");

    public async Task<bool> CheckAsync(string sub, string relation, Guid messageId)
    {
        try
        {
            var response = await Client.Check(new ClientCheckRequest
            {
                User = User(sub),
                Relation = relation,
                Object = Message(messageId)
            });
            return response.Allowed == true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check bij de PDP mislukt");
            throw new PdpUnavailableException(ex);
        }
    }

    public async Task<List<Guid>> ListAsync(string sub, string relation)
    {
        try
        {
            var response = await Client.ListObjects(new ClientListObjectsRequest
            {
                User = User(sub),
                Relation = relation,
                Type = "message"
            });
            return response.Objects
                .Select(o => Guid.Parse(o.Substring(MessagePrefix.Length)))
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ListObjects bij de PDP mislukt");
            throw new PdpUnavailableException(ex);
        }
    }

    public async Task WriteAsync(Guid messageId, string sender, string recipient)
    {
        await Client.Write(
            new ClientWriteRequest
            {
                Writes = new List<ClientTupleKey>
                {
                    new() { User = User(sender), Relation = "sender", Object = Message(messageId) },
                    new() { User = User(recipient), Relation = "recipient", Object = Message(messageId) }
                }
            },
            new ClientWriteOptions
            {
                Conflict = new ConflictOptions { OnDuplicateWrites = OnDuplicateWrites.Ignore }
            });
    }

    public async Task DeleteAsync(Guid messageId, string sender, string recipient)
    {
        await Client.Write(
            new ClientWriteRequest
            {
                Deletes = new List<ClientTupleKeyWithoutCondition>
                {
                    new() { User = User(sender), Relation = "sender", Object = Message(messageId) },
                    new() { User = User(recipient), Relation = "recipient", Object = Message(messageId) }
                }
            },
            new ClientWriteOptions
            {
                Conflict = new ConflictOptions { OnMissingDeletes = OnMissingDeletes.Ignore }
            });
    }
}
