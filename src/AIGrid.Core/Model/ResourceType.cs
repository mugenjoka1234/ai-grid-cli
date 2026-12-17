namespace AIGrid.Core.Model
{
    /// <summary>The four tradeable resources (the rules, the rules).</summary>
    public enum ResourceType
    {
        Electricity,
        Water,
        Chips,
        Bandwidth,
    }

    /// <summary>
    /// What a facility burns. Distinct from ResourceType because a facility may burn
    /// any Electricity/Water mix (dual-resource, the rules P10) or nothing at all.
    /// </summary>
    public enum FuelKind
    {
        None,
        Electricity,
        Water,
        Chips,
        Bandwidth,
        ElectricityOrWater,
    }

    public static class FuelKindExtensions
    {
        /// <summary>Whether a facility with this fuel kind can store/burn the given resource.</summary>
        public static bool Accepts(this FuelKind fuel, ResourceType resource) => fuel switch
        {
            FuelKind.Electricity => resource == ResourceType.Electricity,
            FuelKind.Water => resource == ResourceType.Water,
            FuelKind.Chips => resource == ResourceType.Chips,
            FuelKind.Bandwidth => resource == ResourceType.Bandwidth,
            FuelKind.ElectricityOrWater => resource == ResourceType.Electricity || resource == ResourceType.Water,
            _ => false,
        };
    }
}
