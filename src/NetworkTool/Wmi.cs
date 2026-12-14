namespace NetworkTool;

sealed partial class WindowsStore
{
    // Query the local Windows providers directly. Keep COM objects on the
    // inventory worker and project only the values the UI uses.
    static dynamic Wmi(string scope)
    {
        dynamic locator = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        return locator.ConnectServer(".", scope);
    }

    static IEnumerable<object> QueryWmi(string scope, string query, bool includeHidden = false)
    {
        dynamic service = Wmi(scope);
        dynamic rows;
        if (includeHidden)
        {
            dynamic context = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemNamedValueSet", true)!)!;
            context.Add("IncludeHidden", true);
            const int returnImmediately = 0x10;
            rows = service.ExecQuery(query, "WQL", returnImmediately, context);
        }
        else rows = service.ExecQuery(query);
        foreach (object row in rows)
            yield return row;
    }

    static object? Property(object row, string name) => ((dynamic)row).Properties_.Item(name).Value;
    static string Field(object row, string name) => Property(row, name)?.ToString() ?? "";
}
