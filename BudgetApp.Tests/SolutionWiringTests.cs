using System.Reflection;

namespace BudgetApp.Tests;

// Test minimal : vérifie que la solution est correctement câblée
// (les projets Core et Infrastructure sont bien référencés par les tests).
public class SolutionWiringTests
{
    [Theory]
    [InlineData("BudgetApp.Core")]
    [InlineData("BudgetApp.Infrastructure")]
    public void Les_projets_references_sont_chargeables(string assemblyName)
    {
        var assembly = Assembly.Load(assemblyName);

        Assert.Equal(assemblyName, assembly.GetName().Name);
    }
}
