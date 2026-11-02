using System.Reflection;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Garde-fou : aucun type de BudgetApp.Core ne doit utiliser les types à virgule flottante ou décimal
// pour un champ, une propriété, un événement, un constructeur, une méthode ou un paramètre.
// Les montants sont des entiers en centimes (cahier des charges §6.1 et §28, point 28).
public class CorePublicApiTests
{
    private const BindingFlags AllMembers =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    [Fact]
    public void Aucun_type_de_Core_n_utilise_float_double_ou_decimal()
    {
        var types = typeof(Money).Assembly.GetTypes();

        var found = FindForbiddenMembers(types);

        Assert.Empty(found);
    }

    [Fact]
    public void Le_controle_detecte_un_type_qui_utilise_un_nombre_a_virgule()
    {
        var found = FindForbiddenMembers(new[] { typeof(Math) });

        Assert.NotEmpty(found);
    }

    private static List<string> FindForbiddenMembers(IEnumerable<Type> types)
    {
        var found = new List<string>();

        foreach (var type in types)
        {
            if (type.BaseType is { } baseType && IsForbidden(baseType))
                found.Add($"{type.FullName} : type de base {baseType}");

            foreach (var implemented in type.GetInterfaces().Where(IsForbidden))
                found.Add($"{type.FullName} : interface {implemented}");

            foreach (var field in type.GetFields(AllMembers).Where(f => IsForbidden(f.FieldType)))
                found.Add($"{type.FullName}.{field.Name} : champ {field.FieldType}");

            foreach (var property in type.GetProperties(AllMembers).Where(p => IsForbidden(p.PropertyType)))
                found.Add($"{type.FullName}.{property.Name} : propriété {property.PropertyType}");

            foreach (var item in type.GetEvents(AllMembers).Where(e => e.EventHandlerType is { } handler && IsForbidden(handler)))
                found.Add($"{type.FullName}.{item.Name} : événement {item.EventHandlerType}");

            foreach (var constructor in type.GetConstructors(AllMembers).Where(c => c.GetParameters().Any(p => IsForbidden(p.ParameterType))))
                found.Add($"{type.FullName} : paramètre de constructeur");

            foreach (var method in type.GetMethods(AllMembers))
            {
                if (IsForbidden(method.ReturnType))
                    found.Add($"{type.FullName}.{method.Name} : valeur de retour {method.ReturnType}");

                if (method.GetParameters().Any(p => IsForbidden(p.ParameterType)))
                    found.Add($"{type.FullName}.{method.Name} : paramètre");
            }
        }

        return found;
    }

    // Couvre aussi les tableaux, les références et les types génériques (par exemple un nombre nullable ou une liste).
    private static bool IsForbidden(Type type)
    {
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
            return true;

        if (type.HasElementType)
            return IsForbidden(type.GetElementType()!);

        if (type.IsGenericType)
            return type.GetGenericArguments().Any(IsForbidden);

        return false;
    }
}
