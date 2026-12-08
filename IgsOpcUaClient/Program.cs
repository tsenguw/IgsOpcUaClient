// IGS_OPCUA：連線 Proficy Industrial Gateway Server (IGS) OPC UA Server 的 .NET 8 主控台範例
// 以應用程式憑證 + Basic256Sha256 / SignAndEncrypt 建立安全通道，帳密登入，
// 支援：endpoints（列出端點）、browse（瀏覽）、read（讀取）、write（寫入）。
using System.Text.Json;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace IgsOpcUaClient;

public sealed class Settings
{
    public string EndpointUrl { get; set; } = "opc.tcp://localhost:49320";
    public string SecurityPolicy { get; set; } = "Basic256Sha256";
    public string SecurityMode { get; set; } = "SignAndEncrypt";
    public string? Username { get; set; } = "Administrator";
    public string? Password { get; set; } = "";
    public string PkiRoot { get; set; } = "pki";
    public bool AutoAcceptServerCertificate { get; set; }
}

public static class Program
{
    private const string AppName = "IGS_OPCUA Client";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        var settings = LoadSettings();
        // 環境變數可覆寫設定（Docker / WSL 使用）
        settings.EndpointUrl = Environment.GetEnvironmentVariable("IGS_ENDPOINT_URL") ?? settings.EndpointUrl;
        settings.PkiRoot = Environment.GetEnvironmentVariable("IGS_PKI_ROOT") ?? settings.PkiRoot;
        settings.Username = Environment.GetEnvironmentVariable("IGS_USERNAME") ?? settings.Username;
        settings.Password = Environment.GetEnvironmentVariable("IGS_PASSWORD") ?? settings.Password;
        // 命令列可覆寫端點：--url opc.tcp://host:49320
        var argList = args.ToList();
        var urlIdx = argList.IndexOf("--url");
        if (urlIdx >= 0 && urlIdx + 1 < argList.Count)
        {
            settings.EndpointUrl = argList[urlIdx + 1];
            argList.RemoveRange(urlIdx, 2);
        }
        if (argList.Remove("--trust-server")) settings.AutoAcceptServerCertificate = true;

        var command = argList[0].ToLowerInvariant();
        var rest = argList.Skip(1).ToArray();

        try
        {
            var config = await BuildConfigurationAsync(settings);

            if (command == "endpoints")
            {
                ListEndpoints(config, settings.EndpointUrl);
                return 0;
            }

            using var session = await ConnectAsync(config, settings);
            PrintNamespaces(session);

            switch (command)
            {
                case "browse":
                    var start = rest.Length > 0 ? NodeId.Parse(rest[0]) : ObjectIds.ObjectsFolder;
                    var depth = rest.Length > 1 ? int.Parse(rest[1]) : 1;
                    Browse(session, start, depth, 0);
                    break;
                case "read":
                    if (rest.Length == 0) throw new ArgumentException("read 需要至少一個 NodeId");
                    Read(session, rest);
                    break;
                case "write":
                    if (rest.Length < 2) throw new ArgumentException("write 需要 <NodeId> <Value>");
                    Write(session, rest[0], string.Join(' ', rest.Skip(1)));
                    break;
                default:
                    PrintUsage();
                    return 1;
            }

            await session.CloseAsync(10000, true, CancellationToken.None);
            return 0;
        }
        catch (ServiceResultException sre)
        {
            Console.Error.WriteLine($"[OPC UA 錯誤] {sre.StatusCode}: {sre.Message}");
            if (sre.StatusCode == StatusCodes.BadSecurityChecksFailed ||
                sre.StatusCode == StatusCodes.BadCertificateUntrusted)
            {
                Console.Error.WriteLine("提示：IGS 尚未信任本用戶端憑證。請在系統匣 IGS 圖示按右鍵 > OPC UA Configuration > Trusted Clients，");
                Console.Error.WriteLine("  Import pki/own/certs 內的 .der（若已列出且有紅色 X 則選取後按 Trust），再於系統匣圖示按右鍵 > Reinitialize。");
            }
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[錯誤] {ex.GetType().Name}: {ex.Message}");
            if (ex is System.Net.Sockets.SocketException)
                Console.Error.WriteLine($"提示：連不到 {settings.EndpointUrl}，請確認 IGS Runtime 已啟動、Project Properties 的 OPC UA 已 Enable，且 OPC UA Configuration > Server Endpoints 的連接埠與此相同。");
            return 3;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            用法: IgsOpcUaClient <command> [args] [--url opc.tcp://host:49320] [--trust-server]

              endpoints                       列出伺服器提供的端點與安全策略（不需登入）
              browse [NodeId] [depth]         瀏覽節點，預設從 Objects 往下 1 層
              read <NodeId> [NodeId ...]      讀取一或多個節點的值
              write <NodeId> <Value>          寫入值（自動依節點目前的資料型別轉換）

            NodeId 範例（IGS 標籤）:  "ns=2;s=Channel1.Device1.Tag1"
            ns 的數字請以程式啟動時列出的 Namespace 表為準。
            設定檔: appsettings.json（端點、帳密、安全策略、憑證目錄）
            """);
    }

    private static Settings LoadSettings()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path)) return new Settings();
        return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path),
                   new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
               ?? new Settings();
    }

    // ---------- 應用程式設定與憑證 ----------
    private static async Task<ApplicationConfiguration> BuildConfigurationAsync(Settings s)
    {
        var pki = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, s.PkiRoot));
        var host = Utils.GetHostName();

        var config = new ApplicationConfiguration
        {
            ApplicationName = AppName,
            ApplicationUri = $"urn:{host}:IGS_OPCUA:Client",
            ProductUri = "urn:IGS_OPCUA:Client",
            ApplicationType = ApplicationType.Client,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "own"),
                    SubjectName = $"CN={AppName}, O=IGS_OPCUA, DC={host}"
                },
                TrustedPeerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "trusted")
                },
                TrustedIssuerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "issuer")
                },
                RejectedCertificateStore = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pki, "rejected")
                },
                AutoAcceptUntrustedCertificates = false,
                RejectSHA1SignedCertificates = true,
                MinimumCertificateKeySize = 2048,
                AddAppCertToTrustedStore = false
            },
            TransportQuotas = new TransportQuotas { OperationTimeout = 15000 },
            ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 },
            TraceConfiguration = new TraceConfiguration()
        };

        await config.ValidateAsync(ApplicationType.Client);

        // 伺服器憑證驗證：未信任時預設拒絕，並把伺服器憑證放進 pki/rejected 供人工審核
        config.CertificateValidator.CertificateValidation += (_, e) =>
        {
            if (e.Error.StatusCode == StatusCodes.BadCertificateUntrusted ||
                e.Error.StatusCode == StatusCodes.BadCertificateChainIncomplete ||
                e.Error.StatusCode == StatusCodes.BadCertificateHostNameInvalid)
            {
                Console.WriteLine($"[憑證] 伺服器憑證未受信任: {e.Certificate.Subject}");
                Console.WriteLine($"       Thumbprint: {e.Certificate.Thumbprint}");
                if (s.AutoAcceptServerCertificate)
                {
                    Console.WriteLine("       已依設定接受，並加入 pki/trusted。");
                    e.Accept = true;
                    TrustServerCertificate(config, e.Certificate);
                }
                else
                {
                    Console.WriteLine("       若確認無誤，請加上 --trust-server 再執行一次，");
                    Console.WriteLine($"       或手動將 {Path.Combine(pki, "rejected", "certs")} 內的 .der 移到 {Path.Combine(pki, "trusted", "certs")}。");
                }
            }
        };

        // 建立 / 檢查用戶端自簽憑證（第一次執行會產生 pki/own 下的憑證）
        var app = new ApplicationInstance { ApplicationName = AppName, ApplicationType = ApplicationType.Client, ApplicationConfiguration = config };
        var ok = await app.CheckApplicationInstanceCertificatesAsync(false, CertificateFactory.DefaultLifeTime);
        if (!ok) throw new InvalidOperationException("無法建立或載入用戶端應用程式憑證。");

        var own = config.SecurityConfiguration.ApplicationCertificate.Certificate;
        Console.WriteLine($"[憑證] 用戶端憑證: {own?.Subject}  Thumbprint: {own?.Thumbprint}");
        Console.WriteLine($"       公開憑證檔位置: {Path.Combine(pki, "own", "certs")}");
        return config;
    }

    private static void TrustServerCertificate(ApplicationConfiguration config, System.Security.Cryptography.X509Certificates.X509Certificate2 cert)
    {
        using var store = config.SecurityConfiguration.TrustedPeerCertificates.OpenStore();
        try { store.AddAsync(new System.Security.Cryptography.X509Certificates.X509Certificate2(cert.RawData), null).GetAwaiter().GetResult(); }
        catch (ArgumentException) { /* 已存在 */ }
    }

    // ---------- 端點 ----------
    private static EndpointDescriptionCollection GetEndpoints(ApplicationConfiguration config, string url)
    {
        var epConfig = EndpointConfiguration.Create(config);
        using var discovery = DiscoveryClient.Create(config, new Uri(url), epConfig);
        return discovery.GetEndpoints(null);
    }

    private static void ListEndpoints(ApplicationConfiguration config, string url)
    {
        foreach (var ep in GetEndpoints(config, url))
        {
            Console.WriteLine($"{ep.EndpointUrl}  {SecurityPolicies.GetDisplayName(ep.SecurityPolicyUri)}  {ep.SecurityMode}  " +
                              $"Tokens: {string.Join(",", ep.UserIdentityTokens.Select(t => t.TokenType))}");
        }
    }

    private static async Task<ISession> ConnectAsync(ApplicationConfiguration config, Settings s)
    {
        var policyUri = SecurityPolicies.GetUri(s.SecurityPolicy)
                        ?? throw new ArgumentException($"未知的安全策略: {s.SecurityPolicy}");
        var mode = Enum.Parse<MessageSecurityMode>(s.SecurityMode, ignoreCase: true);

        var endpoints = GetEndpoints(config, s.EndpointUrl);
        var selected = endpoints.FirstOrDefault(e => e.SecurityPolicyUri == policyUri && e.SecurityMode == mode)
            ?? throw new InvalidOperationException(
                $"伺服器沒有提供 {s.SecurityPolicy}/{s.SecurityMode} 端點。請在 IGS 的 OPC UA Configuration > Server Endpoints 編輯端點，勾選 {s.SecurityPolicy} 的 Sign and Encrypt，並 Reinitialize。");

        // 伺服器回報的端點通常用電腦名稱（與伺服器憑證一致）。只有在該名稱無法解析時，才改用使用者指定的主機。
        var reported = new Uri(selected.EndpointUrl);
        bool resolvable;
        try { resolvable = System.Net.Dns.GetHostAddresses(reported.DnsSafeHost).Length > 0; }
        catch { resolvable = false; }
        if (!resolvable)
        {
            var requested = new Uri(s.EndpointUrl);
            selected.EndpointUrl = new UriBuilder(selected.EndpointUrl) { Host = requested.DnsSafeHost, Port = requested.Port }.ToString();
        }

        Console.WriteLine($"[連線] {selected.EndpointUrl}  {s.SecurityPolicy} / {mode}");

        var endpoint = new ConfiguredEndpoint(null, selected, EndpointConfiguration.Create(config));
        IUserIdentity identity = string.IsNullOrEmpty(s.Username)
            ? new UserIdentity(new AnonymousIdentityToken())
            : new UserIdentity(s.Username, System.Text.Encoding.UTF8.GetBytes(s.Password ?? string.Empty));

        var session = await DefaultSessionFactory.Instance.CreateAsync(config, endpoint, false, false, AppName, 60000, identity, null);
        Console.WriteLine($"[連線] 成功，SessionId = {session.SessionId}");
        return session;
    }

    private static void PrintNamespaces(ISession session)
    {
        Console.WriteLine("[Namespace 表]");
        for (var i = 0; i < session.NamespaceUris.Count; i++)
            Console.WriteLine($"  ns={i}  {session.NamespaceUris.GetString((uint)i)}");
        Console.WriteLine();
    }

    // ---------- 瀏覽 ----------
    private static void Browse(ISession session, NodeId nodeId, int maxDepth, int level)
    {
        session.Browse(null, null, nodeId, 0u, BrowseDirection.Forward,
            ReferenceTypeIds.HierarchicalReferences, true,
            (uint)(NodeClass.Object | NodeClass.Variable),
            out var continuation, out var refs);

        while (continuation != null)
        {
            session.BrowseNext(null, false, continuation, out continuation, out var more);
            refs.AddRange(more);
        }

        foreach (var r in refs)
        {
            var child = ExpandedNodeId.ToNodeId(r.NodeId, session.NamespaceUris);
            Console.WriteLine($"{new string(' ', level * 2)}{(r.NodeClass == NodeClass.Variable ? "[V]" : "[O]")} {r.DisplayName?.Text}  ->  {child}");
            if (level + 1 < maxDepth) Browse(session, child, maxDepth, level + 1);
        }
    }

    // ---------- 讀取 ----------
    private static void Read(ISession session, IEnumerable<string> nodeIds)
    {
        var toRead = new ReadValueIdCollection(nodeIds.Select(id => new ReadValueId
        {
            NodeId = NodeId.Parse(id),
            AttributeId = Attributes.Value
        }));

        session.Read(null, 0, TimestampsToReturn.Both, toRead, out var results, out _);
        for (var i = 0; i < results.Count; i++)
        {
            var dv = results[i];
            Console.WriteLine($"{toRead[i].NodeId} = {dv.Value} ({dv.WrappedValue.TypeInfo?.BuiltInType})  " +
                              $"Status={dv.StatusCode}  SourceTime={dv.SourceTimestamp:O}");
        }
    }

    // ---------- 寫入 ----------
    private static void Write(ISession session, string nodeIdText, string valueText)
    {
        var nodeId = NodeId.Parse(nodeIdText);

        // 先讀目前值取得資料型別，再把字串轉成對應型別
        var current = session.ReadValue(nodeId);
        var builtIn = current.WrappedValue.TypeInfo?.BuiltInType ?? BuiltInType.String;
        object converted = builtIn switch
        {
            BuiltInType.Boolean => bool.Parse(valueText),
            BuiltInType.String => valueText,
            _ => ConvertScalar(valueText, builtIn)
        };

        var toWrite = new WriteValueCollection
        {
            new WriteValue
            {
                NodeId = nodeId,
                AttributeId = Attributes.Value,
                // 只寫 Value，不帶時間戳（多數伺服器不接受用戶端指定時間戳）
                Value = new DataValue(new Variant(converted))
            }
        };

        session.Write(null, toWrite, out var results, out _);
        Console.WriteLine($"寫入 {nodeId} = {converted} ({builtIn}) -> {results[0]}");
        if (StatusCode.IsGood(results[0]))
        {
            var after = session.ReadValue(nodeId);
            Console.WriteLine($"回讀 {nodeId} = {after.Value}");
        }
        else if (results[0] == StatusCodes.BadUserAccessDenied || results[0] == StatusCodes.BadNotWritable)
        {
            Console.WriteLine("提示：請在 IGS Administration > Settings > User Manager 確認登入帳號有寫入權限，並確認該 tag 的 Client Access 為 Read/Write。");
        }
    }

    private static object ConvertScalar(string text, BuiltInType type)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        return type switch
        {
            BuiltInType.SByte => sbyte.Parse(text, ci),
            BuiltInType.Byte => byte.Parse(text, ci),
            BuiltInType.Int16 => short.Parse(text, ci),
            BuiltInType.UInt16 => ushort.Parse(text, ci),
            BuiltInType.Int32 => int.Parse(text, ci),
            BuiltInType.UInt32 => uint.Parse(text, ci),
            BuiltInType.Int64 => long.Parse(text, ci),
            BuiltInType.UInt64 => ulong.Parse(text, ci),
            BuiltInType.Float => float.Parse(text, ci),
            BuiltInType.Double => double.Parse(text, ci),
            BuiltInType.DateTime => DateTime.Parse(text, ci, System.Globalization.DateTimeStyles.AdjustToUniversal),
            _ => throw new NotSupportedException($"範例程式未支援寫入型別 {type}")
        };
    }
}

