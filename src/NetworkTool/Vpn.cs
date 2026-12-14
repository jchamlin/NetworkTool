namespace NetworkTool;

sealed partial class WindowsStore
{
    // RAS connections have interface GUIDs even while disconnected. NetworkProfile
    // event 20002 can refer to them before IP Helper has an active interface.
    internal static void ReadVpnConnections(Inventory data, bool details = true)
    {
        foreach (bool allUsers in new[] { false, true })
        {
            var scope = allUsers ? "All users" : "Current user";
            try
            {
                // Invoke the same Windows provider as Get-VpnConnection for each phone book.
                dynamic provider = Wmi(@"root\Microsoft\Windows\RemoteAccess\Client").Get("PS_VpnConnection");
                dynamic inputs = provider.Methods_.Item("Get").InParameters.SpawnInstance_();
                inputs.Properties_.Item("AllUserConnection").Value = allUsers;
                object? result = provider.ExecMethod_("Get", inputs);
                if (result == null) continue; // Empty phone book.
                if (Convert.ToUInt32(Property(result, "ReturnValue")) != 0)
                    throw new InvalidOperationException("Provider returned " + Field(result, "ReturnValue"));
                if (Property(result, "cmdletOutput") is not Array rows) continue;
                foreach (object row in rows)
                {
                    if (!Guid.TryParse(Field(row, "Guid"), out var id) || id == Guid.Empty) continue;
                    string state = Field(row, "ConnectionStatus");
                    var x = AddVpn(data, id, Field(row, "Name"), Field(row, "TunnelType"), scope,
                        state.Equals("Connected", StringComparison.OrdinalIgnoreCase));
                    x.State = state.Length == 0 ? "Unknown" : state;
                    if (!details) continue;
                    try { Profile(x, row); }
                    catch (Exception e) { x.VpnFields.Add(("VPN details", e.Message)); }
                }
            }
            catch (Exception e) { data.Warnings.Add($"VPN connections ({scope}): " + e.Message); }
        }
        if (details) Sharing(data);
    }

    // Only project named settings. Raw VPN/EAP XML, provider blobs and secret
    // fields must never reach the UI, clipboard or registry source list.
    static object? Optional(object row, string key)
    {
        try { var value = Property(row, key); return value is DBNull ? null : value; }
        catch (System.Runtime.InteropServices.COMException) { return null; }
    }

    static string ValueText(object? value) => value switch
    {
        null => "",
        bool flag => flag ? "Yes" : "No",
        Array list => string.Join(", ", list.Cast<object>().Select(ValueText).Where(s => s != "")),
        _ => value.ToString() ?? ""
    };

    internal static string SignIn(string methods, bool windowsLogon, bool otp, bool machine, uint eapType)
    {
        if (otp) return "One-time password";
        if (machine || methods.Contains("MachineCertificate", StringComparison.OrdinalIgnoreCase)) return "Machine certificate";
        if (windowsLogon) return "Windows sign-in credentials";
        if (eapType == 13) return "Smart card or certificate";
        if (methods.Contains("Eap", StringComparison.OrdinalIgnoreCase)) return "Extensible Authentication Protocol (EAP)";
        return methods.Length == 0 ? "Not reported" : "Username and password";
    }

    static void Profile(Item x, object row)
    {
        string Get(string key) => ValueText(Optional(row, key));
        void Add(string key, string value)
        {
            if (value.Length > 0) x.VpnFields.Add((key, value));
        }
        Add("Server name or address", Get("ServerAddress"));
        string ipsec = Get("L2tpIPsecAuth");
        string kind = x.Type switch
        {
            "PPTP" => "Point to Point Tunneling Protocol (PPTP)",
            "L2TP" when ipsec.Equals("Psk", StringComparison.OrdinalIgnoreCase) => "L2TP/IPsec with pre-shared key",
            "L2TP" when ipsec.Equals("Certificate", StringComparison.OrdinalIgnoreCase) => "L2TP/IPsec with certificate",
            "L2TP" => "L2TP/IPsec", "SSTP" => "Secure Socket Tunneling Protocol (SSTP)",
            "IKEV2" => "IKEv2", "AUTOMATIC" => "Automatic", _ => x.Type
        };
        Add("VPN type", kind);
        if (x.Type is "L2TP" or "AUTOMATIC" && ipsec.Length > 0)
            Add("L2TP authentication", ipsec.Equals("Psk", StringComparison.OrdinalIgnoreCase) ? "Pre-shared key (hidden)" : ipsec);
        string methods = Get("AuthenticationMethod");
        var options = new List<(string Name, string Value)>();
        VpnRas.SignInInfo auth = new("Unavailable", "", false, false, 0);
        try { auth = VpnRas.ReadSettings(x, options); }
        catch (Exception e) { options.Add(("Windows dial-up settings", e.Message)); }
        string signIn = SignIn(methods, Optional(row, "UseWinlogonCredential") is true, auth.Otp, auth.Machine, auth.Eap);
        Add("Type of sign-in info", signIn);
        Add("Username", auth.User);
        Add("Domain", auth.Domain);
        if (signIn == "Username and password") Add("Password", "Managed by Windows (hidden)");
        Add("Authentication protocols", methods.Replace("MsChapv2", "MS-CHAP v2", StringComparison.OrdinalIgnoreCase));
        Add("Remember sign-in info", Get("RememberCredential"));
        Add("Use Windows logon credentials", Get("UseWinlogonCredential"));
        Add("Data encryption", Get("EncryptionLevel"));
        Add("Split tunneling", Get("SplitTunneling"));
        Add("DNS suffix", Get("DnsSuffix") is { Length: > 0 } suffix ? suffix : "(none)");
        Add("Idle disconnect", Get("IdleDisconnectSeconds") switch { "0" => "Never", "" => "", var t => t + " seconds" });
        x.VpnFields.AddRange(options);
        Add("Profile type", Get("ProfileType") switch { "Inbox" => "Windows (built-in)", var type => type });
        Add("Provisioning authority", Get("ProvisioningAuthority"));
        Add("Network Access Protection", Get("NapState"));
        Add("Automatic triggers", Get("IsAutoTriggerEnabled"));
        Add("Certificate EKU filter", Get("MachineCertificateEKUFilter"));
        if (Optional(row, "MachineCertificateIssuerFilter") is byte[] { Length: > 0 } cert)
        {
            try
            {
                using var issuer = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(cert);
                Add("Certificate issuer filter", issuer.Subject);
            }
            catch (System.Security.Cryptography.CryptographicException) { Add("Certificate issuer filter", "Configured"); }
        }
        void Nested(object parent, string property, params (string Label, string Key)[] fields)
        {
            var obj = Optional(parent, property);
            if (obj == null) return;
            foreach (var child in obj is Array array ? array.Cast<object>() : new[] { obj })
            {
                if (child is null or DBNull) continue;
                foreach (var (label, key) in fields) Add(label, ValueText(Optional(child, key)));
                if (property == "VpnTrigger") Nested(child, "dnsConfig", ("Trigger DNS suffix", "DnsSuffix"),
                    ("Trigger DNS servers", "DnsIPAddress"), ("Trigger suffix list", "DnsSuffixSearchList"));
            }
        }
        Nested(row, "ServerList", ("Server label", "FriendlyName"), ("VPN server", "ServerAddress"));
        Nested(row, "Routes", ("Route prefix", "DestinationPrefix"), ("Route metric", "RouteMetric"), ("Route family", "AddressFamily"));
        Nested(row, "IPSecCustomPolicy", ("IPsec authentication", "AuthenticationTransformConstants"),
            ("IPsec cipher", "CipherTransformConstants"), ("DH group", "DHGroup"), ("IKE encryption", "EncryptionMethod"),
            ("IKE integrity", "IntegrityCheckMethod"), ("Perfect forward secrecy", "PfsGroup"));
        if (Optional(row, "Proxy") is { } proxy && !string.IsNullOrEmpty(ValueText(Optional(proxy, "AutoConfigurationScript"))))
            Add("Proxy setup script", "Configured");
        Nested(row, "Proxy", ("Proxy auto-detect", "AutoDetect"), ("Proxy server", "ProxyServer"),
            ("Proxy exclusions", "ExceptionPrefix"), ("Bypass for local addresses", "BypassProxyForLocal"));
        Nested(row, "VpnTrigger", ("Trigger applications", "ApplicationID"), ("Trusted networks", "TrustedNetwork"),
            ("Trigger search list", "DnsSuffixSearchList"));
    }

    static void Sharing(Inventory data)
    {
        var vpns = data.Items.Values.Where(i => i.Vpn).ToDictionary(i => i.Key.Id);
        if (vpns.Count == 0) return;
        var states = new Dictionary<Guid, string>();
        try
        {
            dynamic manager = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.HNetShare", true)!)!;
            if (manager.SharingInstalled)
            {
                foreach (dynamic connection in manager.EnumEveryConnection)
                {
                    string idText = manager.NetConnectionProps(connection).Guid;
                    if (!Guid.TryParse(idText, out Guid id) || !vpns.ContainsKey(id)) continue;
                    dynamic cfg = manager.INetSharingConfigurationForINetConnection(connection);
                    states[id] = !cfg.SharingEnabled ? "Off" : cfg.SharingConnectionType == 0 ? "On (shared Internet connection)" : "On (home network)";
                }
            }
        }
        catch (Exception) { } // Optional service and permissions vary.
        foreach (var (id, x) in vpns) x.VpnFields.Add(("Internet Connection Sharing", states.GetValueOrDefault(id, "Not reported by Windows")));
    }

    internal static void PrepareVpnMenu(Item x)
    {
        if (!x.Vpn || !x.Menu.Any(a => a.Verb is "connect" or "disconnect")) return;
        // The shell can call the same picker verb "connect" in either state.
        // Keep its position and permissions, but bind the exact action shown.
        bool connected = x.Connected;
        bool stable = x.State is "Connected" or "Disconnected" && connected == (x.State == "Connected");
        x.Menu = x.Menu.Select(a => a.Verb is "connect" or "disconnect"
            ? a with { Title = connected ? "Disconnect" : "Connect", Verb = connected ? "disconnect" : "connect",
                Enabled = a.Enabled && stable, IsDefault = true }
            : a with { IsDefault = false }).ToArray();
    }

    public Task SetVpnConnectionAsync(Item item, nint owner, bool connect) => VpnRas.ChangeAsync(item, owner, connect);

    internal static Item AddVpn(Inventory data, Guid id, string name, string tunnel, string scope, bool connected)
    {
        var x = Ensure(data, Kind.Connection, id);
        x.Vpn = true;
        x.Name = name;
        x.Type = tunnel.ToUpperInvariant();
        x.Hardware = "VPN connection";
        x.Role = scope;
        x.Online = connected;
        x.State = connected ? "Connected" : "Disconnected";
        x.Sources.Add(new("VPN connection", "Windows VPN client · " + scope,
            [("Connection name", name), ("Tunnel type", x.Type), ("Interface ID", x.Key.GuidText)]));
        return x;
    }
}
