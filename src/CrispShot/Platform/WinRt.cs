using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace CrispShot.Platform;

/// <summary>
/// Late binding to Windows Runtime APIs through reflection, so the exe has no compile-time WinRT
/// reference, needs no extra DLL and still builds on Linux (PLAN 5.8).
/// </summary>
internal static class WinRt
{
    private static readonly Lazy<MethodInfo> AsTaskDefinition = new Lazy<MethodInfo>(FindAsTask);

    /// <summary>A WinRT type by its full name. Types resolve by namespace through the WinRT binder;
    /// the assembly part of the name differs between documentation and Windows versions, so the
    /// known spellings are tried in turn.</summary>
    public static Type Type(string fullName)
    {
        Exception? last = null;
        foreach (var assembly in new[] { "Windows.Foundation", "Windows", "Windows.Foundation.UniversalApiContract" })
        {
            try
            {
                var type = System.Type.GetType(fullName + ", " + assembly + ", ContentType=WindowsRuntime", throwOnError: false);
                if (type != null) return type;
            }
            catch (Exception ex)
            {
                last = ex;
            }
        }
        throw new TypeLoadException("The Windows Runtime type " + fullName + " could not be loaded.", last!);
    }

    /// <summary>Waits for an IAsyncOperation&lt;<paramref name="resultType"/>&gt; and returns its
    /// result. WinRT completes on a thread-pool thread, so this does not deadlock on the UI thread.</summary>
    public static object? Await(object operation, Type resultType, TimeSpan timeout)
    {
        var task = (Task)AsTaskDefinition.Value.MakeGenericMethod(resultType).Invoke(null, new[] { operation })!;
        if (!task.Wait(timeout)) throw new TimeoutException("Windows did not answer within " + timeout.TotalSeconds + " s.");
        return task.GetType().GetProperty("Result")!.GetValue(task);
    }

    /// <summary>The innermost exception behind reflection and task wrappers.</summary>
    public static Exception Unwrap(Exception ex)
    {
        while ((ex is TargetInvocationException || ex is AggregateException) && ex.InnerException != null) ex = ex.InnerException;
        return ex;
    }

    public static PropertyInfo Property(Type type, string name) =>
        type.GetProperty(name) ?? throw new MissingMemberException(type.FullName, name);

    public static MethodInfo Method(Type type, string name, int parameters) =>
        type.GetMethods().FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameters)
        ?? throw new MissingMethodException(type.FullName, name);

    // In-box with .NET Framework 4.5+: the WinRT interop helpers.
    private static MethodInfo FindAsTask()
    {
        var interop = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
        var systemExtensions = interop.GetType("System.WindowsRuntimeSystemExtensions", throwOnError: true)!;
        return systemExtensions.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m =>
                   m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 &&
                   m.GetParameters()[0].ParameterType.IsGenericType &&
                   m.GetParameters()[0].ParameterType.GetGenericTypeDefinition().Name == "IAsyncOperation`1")
               ?? throw new MissingMethodException("WindowsRuntimeSystemExtensions.AsTask(IAsyncOperation<T>)");
    }
}
