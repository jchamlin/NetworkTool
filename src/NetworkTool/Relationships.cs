namespace NetworkTool;

record DeviceInfo(string Location, string Service, string DriverPath, Guid? InterfaceId, uint? Problem, uint Flags)
{
    public string Protocol => Service.ToUpperInvariant() switch
    {
        "RASL2TP" => "L2TP", "PPTPMINIPORT" => "PPTP", "RASSSTP" => "SSTP", "RASAGILEVPN" => "IKEV2", _ => ""
    };
    public bool CanDisable => (Flags & 0x2000) != 0; // DN_DISABLEABLE
}

record Relationship(Item Target, string Status, string When, string Evidence, string Hint);

sealed partial class Inventory
{
    // Never use a friendly name or MAC to identify a device. A positive instance
    // ID mismatch takes precedence over a possibly recycled interface GUID.
    static string Assignment(Item device, Item connection)
    {
        if (device.Pnp is not DeviceInfo p || !connection.IsConnection) return "";
        if (connection.Vpn)
            return p.Protocol != "" && (connection.Type == p.Protocol || connection.Type == "AUTOMATIC")
                ? p.Protocol + " capable" : "";
        if (connection.Device.Length != 0)
            return connection.Device.Equals(device.Device, StringComparison.OrdinalIgnoreCase) ? "Device ID" : "";
        return connection.Key.Id == p.InterfaceId ? "Interface ID" : "";
    }

    public IEnumerable<Relationship> Relationships(Item item)
    {
        foreach (var (target, use) in Related(item).OrderByDescending(r => r.Use.Current).ThenByDescending(r => r.Use.Seen))
            yield return new(target, item.IsConnection ? use.Current ? "Connected" : "Previous" : target.Status,
                use.When, use.Evidence, $"Both IDs recorded: {Usage.Format(use.Direct)}\nInferred: {Usage.Format(use.Inferred)}\nSee History for individual events.");

        if (item.IsDevice || item.IsConnection)
        {
            foreach (var target in Sorted(item.IsDevice ? Kind.Connection : Kind.Adapter))
            {
                var device = item.IsDevice ? item : target;
                var connection = item.IsDevice ? target : item;
                string match = Assignment(device, connection);
                if (match == "") continue;
                yield return new(target, target.Status, connection.Vpn ? "—" : connection.Connected ? "Now" : Usage.Format(Latest(connection)),
                    match, connection.Vpn ? "Compatible tunnel protocol only. Windows did not identify a specific device used by this VPN."
                    : $"{device.Device}\n{connection.Key.GuidText}\nLast seen refers to the connection.");
            }
        }
        if (item.IsConnection) yield break;

        // Keep separate paths through different interfaces. Do not promote
        // VPN capabilities to evidence of a device having used a profile.
        foreach (var connection in Sorted(Kind.Connection).Where(c => !c.Vpn))
        {
            var devices = item.IsDevice ? new[] { item } : Sorted(Kind.Adapter);
            foreach (var device in devices)
            {
                var match = Assignment(device, connection);
                if (match == "") continue;
                foreach (var (profile, use) in Related(connection))
                {
                    if (!item.IsDevice && profile != item) continue;
                    var target = item.IsDevice ? profile : device;
                    yield return new(target, item.IsDevice ? use.Current ? "Connected" : "Previous" : device.Status,
                        use.When, $"Via {connection.Name} · {use.Evidence}",
                        $"{match} → {connection.Name} → {profile.DisplayName}\n{use.Evidence}. Last seen refers to this connection and profile.");
                }
            }
        }
    }
}
