namespace FactoryPulse.Production;

/// <summary>What raw material one unit of each product needs.</summary>
public static class BillOfMaterials
{
    private static readonly Dictionary<string, (string Sku, double PerUnit)[]> Products = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BOTTLE"] = [("PLASTIC-KG", 0.02), ("CAP", 1), ("LABEL", 1)],
        ["JAR"] = [("GLASS-KG", 0.25), ("LID", 1), ("LABEL", 1)]
    };

    public static IReadOnlyCollection<string> KnownProducts => Products.Keys;

    public static bool TryGet(string product, out (string Sku, double PerUnit)[] lines) =>
        Products.TryGetValue(product, out lines!);
}
