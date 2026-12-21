using Api.Jobs;
using Bfs.Seed.Storage;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.RepresentationModel;

namespace Api.Tests;

/// <summary>
/// Terraform legt nur die Tabellen, Container und Queues unter storage: in project.yaml an. Was die
/// registrierten Stores und Jobs brauchen, nennt das Manifest der Bibliothek; hier muss beides passen,
/// sonst fehlt in Azure eine Tabelle, die lokal (Azurite) beim ersten Zugriff einfach entsteht.
/// </summary>
public class StorageManifestTests
{
    [Fact]
    public void ProjectYaml_ListsEverythingTheStoresNeed()
    {
        using var provider = new ServiceCollection().AddSentinelStorage().AddJobExample().BuildServiceProvider();
        var manifest = provider.GetRequiredService<IStorageManifest>().Describe();
        var storage = StorageSection();

        // OnDemand: nur nötig, wenn die App das Feature dahinter nutzt (Locks, Zähler, Migrationen).
        var missing = manifest.Resources
            .Where(r => !r.OnDemand)
            .Where(r => !storage[r.Kind].Contains(r.Name))
            .Select(r => $"{r.Kind} {r.Name}: {string.Join("; ", r.Uses.Select(u => u.Description))}")
            .ToList();

        // Abhilfe: den Namen in project.yaml unter storage.tables, storage.containers bzw. storage.queues eintragen.
        Assert.Empty(missing);
    }

    private static Dictionary<StorageResourceKind, HashSet<string>> StorageSection()
    {
        // YamlDotNet kommt über Bfs.Seed.Auth, das project.yaml damit selbst liest.
        var yaml = new YamlStream();
        using (var reader = new StreamReader(Path.Combine(AppContext.BaseDirectory, "project.yaml")))
        {
            yaml.Load(reader);
        }

        var root = (YamlMappingNode)yaml.Documents[0].RootNode;
        var storage = (YamlMappingNode)root.Children[new YamlScalarNode("storage")];

        HashSet<string> List(string key) =>
            storage.Children.TryGetValue(new YamlScalarNode(key), out var node) && node is YamlSequenceNode items
                ? [.. items.Children.OfType<YamlScalarNode>().Select(i => i.Value!)]
                : [];

        return new()
        {
            [StorageResourceKind.Table] = List("tables"),
            [StorageResourceKind.Container] = List("containers"),
            [StorageResourceKind.Queue] = List("queues"),
        };
    }
}
