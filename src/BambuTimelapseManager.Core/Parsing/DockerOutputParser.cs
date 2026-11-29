using System.Text.Json;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.Core.Parsing;

public static class DockerOutputParser
{
    public static IReadOnlyList<ContainerStatus> Parse(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return [];
        var result = new List<ContainerStatus>();
        var trimmed = output.Trim().TrimStart('\uFEFF');
        if (trimmed.StartsWith('['))
        {
            using var document = JsonDocument.Parse(trimmed);
            foreach (var item in document.RootElement.EnumerateArray()) Add(item, result);
        }
        else
        {
            // Compose v2 emits one JSON object per line; older releases emit an array.
            foreach (var line in trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                using var document = JsonDocument.Parse(line);
                Add(document.RootElement, result);
            }
        }
        return result;
    }

    private static void Add(JsonElement item, List<ContainerStatus> result)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new FormatException("Invalid Docker state JSON.");
        var service = Get(item, "Service");
        var name = Get(item, "Name");
        if (name.Length == 0) name = Get(item, "Names");
        if (service.Length == 0)
            service = ServiceNames.All.FirstOrDefault(s => name.Contains(s, StringComparison.OrdinalIgnoreCase)) ?? name;
        if (service.Length == 0) throw new FormatException("The Docker response does not identify a service.");
        result.Add(new(service, name, Get(item, "State"), Get(item, "Health"),
            Get(item, "Status"), Get(item, "RunningFor")));
    }

    private static string Get(JsonElement item, string property)
    {
        foreach (var value in item.EnumerateObject())
            if (value.Name.Equals(property, StringComparison.OrdinalIgnoreCase))
                return value.Value.ValueKind == JsonValueKind.String ? value.Value.GetString() ?? "" : value.Value.ToString();
        return "";
    }
}
