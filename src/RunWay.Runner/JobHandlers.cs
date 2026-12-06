using System.Reflection;
using Kododo.RunWay.Core.Handlers;
using Microsoft.Extensions.DependencyInjection;

namespace Kododo.RunWay.Runner;

/// <summary>
/// Matches jobs with handlers. A job is stored as the type of its object, so a handler of a base class or an
/// interface handles the jobs of every type derived from it: the runner claims those types too, and runs a job with
/// the handler of its own type, or else of the nearest base class, or else of an interface.
/// </summary>
internal static class JobHandlers
{
    /// <summary>The job types the handlers take.</summary>
    public static IEnumerable<Type> HandledTypes(IEnumerable<Type> handlerTypes) =>
        handlerTypes
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJobHandler<>))
            .Select(i => i.GetGenericArguments()[0])
            .Distinct();

    /// <summary>
    /// The types a runner with these handlers claims: each handled type that can be stored, and every type derived
    /// from it in the assemblies of the application. A derived type in an assembly that is not referenced by the
    /// application, e.g. one loaded later as a plugin, is not found.
    /// </summary>
    public static IReadOnlyCollection<Type> ClaimedTypes(IEnumerable<Type> handlerTypes)
    {
        var handled = HandledTypes(handlerTypes).ToArray();
        var result = new HashSet<Type>(handled.Where(IsStorable));
        // Not object: a handler of object would claim every type of the application.
        var open = handled.Where(t => t != typeof(object) && (t.IsInterface || !t.IsSealed)).ToArray();
        if (open.Length == 0) return result;

        var definingAssemblies = open.Select(t => t.Assembly).ToHashSet();
        foreach (var assembly in ApplicationAssemblies())
        {
            if (!definingAssemblies.Contains(assembly) &&
                !assembly.GetReferencedAssemblies().Any(r => definingAssemblies.Any(d => AssemblyName.ReferenceMatchesDefinition(r, d.GetName()))))
                continue;

            foreach (var type in LoadableTypes(assembly).Where(IsStorable))
            {
                if (open.Any(t => t.IsAssignableFrom(type))) result.Add(type);
            }
        }

        return result;
    }

    /// <summary>The handler of <paramref name="jobType"/>, or else of its nearest base class, or else of an interface.</summary>
    /// <exception cref="InvalidOperationException">There is no handler for the type.</exception>
    public static IJobHandler Resolve(IServiceProvider services, Type jobType)
    {
        for (var type = jobType; type != null && type != typeof(object); type = type.BaseType)
        {
            if (services.GetService(typeof(IJobHandler<>).MakeGenericType(type)) is IJobHandler handler) return handler;
        }

        foreach (var type in jobType.GetInterfaces())
        {
            if (services.GetService(typeof(IJobHandler<>).MakeGenericType(type)) is IJobHandler handler) return handler;
        }

        throw new InvalidOperationException($"No handler of {jobType.FullName}, of its base classes or of its interfaces is registered.");
    }

    private static bool IsStorable(Type type) =>
        type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false } or { IsValueType: true, IsGenericTypeDefinition: false };

    // The assemblies loaded now, and those the entry assembly references, directly or not: a job type may live in a
    // library that nothing has loaded yet when the runner starts.
    private static IEnumerable<Assembly> ApplicationAssemblies()
    {
        var seen = new Dictionary<string, Assembly>();
        var pending = new Queue<Assembly>();
        void Add(Assembly assembly)
        {
            if (assembly.IsDynamic || assembly.FullName is not { } fullName || !seen.TryAdd(fullName, assembly)) return;
            pending.Enqueue(assembly);
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) Add(assembly);
        if (Assembly.GetEntryAssembly() is { } entry) Add(entry);

        while (pending.TryDequeue(out var assembly))
        {
            if (IsFramework(assembly.GetName())) continue;
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (IsFramework(reference) || seen.ContainsKey(reference.FullName)) continue;
                try
                {
                    Add(Assembly.Load(reference));
                }
                catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                }
            }
        }

        return seen.Values;
    }

    private static bool IsFramework(AssemblyName name) =>
        name.Name is { } n && (n.StartsWith("System", StringComparison.Ordinal) || n.StartsWith("Microsoft.", StringComparison.Ordinal)
                               || n is "mscorlib" or "netstandard");

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }
}
