using System.Reflection;
using EstudaConcursos.Application;
using EstudaConcursos.Controllers;
using EstudaConcursos.Domain;
using Xunit;
namespace EstudaConcursos.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void DomainAndApplicationDoNotDependOnInfrastructureOrHttpFrameworks()
    {
        var types = typeof(Topic).Assembly.GetTypes().Where(type =>
            type.Namespace?.StartsWith("EstudaConcursos.Domain", StringComparison.Ordinal) == true ||
            type.Namespace?.StartsWith("EstudaConcursos.Application", StringComparison.Ordinal) == true).ToArray();
        Assert.NotEmpty(types);
        foreach (var type in types)
        {
            var forbidden = Dependencies(type).Where(dependency => IsAdapter(dependency) ||
                dependency.Namespace?.StartsWith("EstudaConcursos.Controllers", StringComparison.Ordinal) == true ||
                dependency.Namespace?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) == true ||
                dependency.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true ||
                dependency.Namespace?.StartsWith("Microsoft.Extensions", StringComparison.Ordinal) == true ||
                (type.Namespace!.StartsWith("EstudaConcursos.Domain", StringComparison.Ordinal) &&
                    dependency.Namespace?.StartsWith("EstudaConcursos.Application", StringComparison.Ordinal) == true)).ToArray();
            Assert.True(forbidden.Length == 0, $"{type.FullName} depende de: {string.Join(", ", forbidden.Select(x => x.FullName))}");
        }
    }
    [Fact]
    public void ControllersDoNotDependOnPersistenceOrExternalAdapters()
    {
        var controllers = typeof(TopicsController).Assembly.GetTypes()
            .Where(type => type.Namespace == "EstudaConcursos.Controllers" && !type.IsAbstract).ToArray();
        Assert.NotEmpty(controllers);
        foreach (var controller in controllers)
            Assert.DoesNotContain(Dependencies(controller), IsAdapter);
    }
    private static bool IsAdapter(Type type) => new[] {
        "EstudaConcursos.Infrastructure", "EstudaConcursos.Configuration", "EstudaConcursos.Middleware",
        "Microsoft.EntityFrameworkCore", "Npgsql", "UglyToad"
    }.Any(prefix => type.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true);
    private static IEnumerable<Type> Dependencies(Type type)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var dependencies = new List<Type>();
        if (type.BaseType is not null)
            dependencies.Add(type.BaseType);
        dependencies.AddRange(type.GetInterfaces());
        dependencies.AddRange(type.GetFields(flags).Select(field => field.FieldType));
        dependencies.AddRange(type.GetProperties(flags).Select(property => property.PropertyType));
        foreach (var member in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
        {
            if (member is MethodInfo method)
                dependencies.Add(method.ReturnType);
            dependencies.AddRange(member.GetParameters().Select(parameter => parameter.ParameterType));
            if (member.GetMethodBody() is { } body)
                dependencies.AddRange(body.LocalVariables.Select(local => local.LocalType));
        }
        return dependencies.SelectMany(Unwrap).Distinct();
    }
    private static IEnumerable<Type> Unwrap(Type type)
    {
        yield return type;
        if (type.HasElementType)
            foreach (var element in Unwrap(type.GetElementType()!))
                yield return element;
        foreach (var argument in type.GetGenericArguments())
            foreach (var dependency in Unwrap(argument))
                yield return dependency;
    }
}
