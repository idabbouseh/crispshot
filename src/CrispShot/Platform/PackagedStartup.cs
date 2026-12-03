using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using CrispShot.Core.Packaging;

namespace CrispShot.Platform;

/// <summary>
/// "Start with Windows" for the Store package: the manifest's <c>desktop:StartupTask</c>
/// (TaskId <see cref="TaskId"/>) through <c>Windows.ApplicationModel.StartupTask</c>, bound late
/// through reflection like Windows OCR, so the exe keeps no compile-time WinRT reference. Only
/// valid with package identity. Every call runs on a thread-pool thread with a time limit, so
/// the UI thread never waits on a WinRT callback that needs it.
/// </summary>
public static class PackagedStartup
{
    public const string TaskId = "CrispShotStartup";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The task's state, or throws with a readable message.</summary>
    public static StartupTaskState GetState() => Run(api => api.State(api.Get()));

    /// <summary>The switch's state, never throws.</summary>
    public static StartupToggleState Describe()
    {
        try
        {
            return StartupToggleState.Describe(GetState());
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read the startup task.", ex);
            return StartupToggleState.Unavailable(ex.Message);
        }
    }

    public static bool IsEnabled
    {
        get
        {
            try
            {
                var state = GetState();
                return state == StartupTaskState.Enabled || state == StartupTaskState.EnabledByPolicy;
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read the startup task.", ex);
                return false;
            }
        }
    }

    /// <summary>Asks Windows to enable or disables the task. False when Windows keeps it in the
    /// other state (turned off by the user in Settings, or by policy).</summary>
    public static bool Set(bool enabled)
    {
        try
        {
            var state = Run(api =>
            {
                object task = api.Get();
                if (enabled) return api.RequestEnable(task);
                api.Disable(task);
                return api.State(task);
            });
            bool on = state == StartupTaskState.Enabled || state == StartupTaskState.EnabledByPolicy;
            Log.Info("Startup task " + (enabled ? "enable" : "disable") + " requested; state now " + state + ".");
            return on == enabled;
        }
        catch (Exception ex)
        {
            Log.Error("Could not change the startup task.", ex);
            return false;
        }
    }

    /// <summary>The kind of activation that started this packaged process (1020 for a StartupTask
    /// start at sign-in), or null when Windows does not say.</summary>
    public static int? ActivationKind()
    {
        try
        {
            var appInstance = WinRt.Type("Windows.ApplicationModel.AppInstance");
            var argsInterface = WinRt.Type("Windows.ApplicationModel.Activation.IActivatedEventArgs");
            var get = appInstance.GetMethod("GetActivatedEventArgs", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null)
                      ?? throw new MissingMethodException("AppInstance", "GetActivatedEventArgs");
            object? args = get.Invoke(null, null);
            if (args == null) return null;
            object? kind = argsInterface.GetProperty("Kind")!.GetValue(args);
            return kind == null ? (int?)null : Convert.ToInt32(kind);
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read how Windows started the app.", WinRt.Unwrap(ex));
            return null;
        }
    }

    private static T Run<T>(Func<Api, T> work)
    {
        var task = Task.Run(() => work(Api.Instance));
        try
        {
            if (!task.Wait(Timeout)) throw new TimeoutException("Windows did not answer within " + Timeout.TotalSeconds + " s.");
            return task.Result;
        }
        catch (AggregateException ex)
        {
            throw WinRt.Unwrap(ex);
        }
    }

    /// <summary>The reflected StartupTask surface; the constructor throws when a piece is missing.</summary>
    private sealed class Api
    {
        private static readonly Lazy<Api> Lazy = new Lazy<Api>(() => new Api());
        private readonly MethodInfo _getAsync;
        private readonly MethodInfo _requestEnableAsync;
        private readonly MethodInfo _disable;
        private readonly PropertyInfo _state;
        private readonly MethodInfo _asTaskOfTask;
        private readonly MethodInfo _asTaskOfState;

        private Api()
        {
            var taskType = WinRt.Type("Windows.ApplicationModel.StartupTask");
            var stateType = WinRt.Type("Windows.ApplicationModel.StartupTaskState");
            _getAsync = WinRt.Method(taskType, "GetAsync", 1);
            _requestEnableAsync = WinRt.Method(taskType, "RequestEnableAsync", 0);
            _disable = WinRt.Method(taskType, "Disable", 0);
            _state = taskType.GetProperty("State") ?? throw new MissingMemberException(taskType.FullName, "State");
            var asTask = WinRt.AsTaskOfOperation();
            _asTaskOfTask = asTask.MakeGenericMethod(taskType);
            _asTaskOfState = asTask.MakeGenericMethod(stateType);
        }

        public static Api Instance => Lazy.Value;

        public object Get()
        {
            object operation = _getAsync.Invoke(null, new object[] { TaskId })!;
            return Await(_asTaskOfTask, operation) ?? throw new InvalidOperationException("The package declares no startup task " + TaskId + ".");
        }

        public StartupTaskState State(object task) => StartupToggleState.FromRaw(Convert.ToInt32(_state.GetValue(task)));

        public StartupTaskState RequestEnable(object task)
        {
            object operation = _requestEnableAsync.Invoke(task, null)!;
            return StartupToggleState.FromRaw(Convert.ToInt32(Await(_asTaskOfState, operation)));
        }

        public void Disable(object task) => _disable.Invoke(task, null);

        private static object? Await(MethodInfo asTask, object operation)
        {
            var task = (Task)asTask.Invoke(null, new[] { operation })!;
            if (!task.Wait(Timeout)) throw new TimeoutException("Windows did not answer within " + Timeout.TotalSeconds + " s.");
            return task.GetType().GetProperty("Result")!.GetValue(task);
        }
    }
}

/// <summary>Late-bound Windows Runtime helpers (the pattern of <c>Features/Ocr/WindowsOcr</c>).</summary>
internal static class WinRt
{
    /// <summary>WinRT types resolve by namespace through the WinRT binder; the assembly part of the
    /// name differs between documentation and Windows versions, so try the known spellings.</summary>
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

    public static MethodInfo Method(Type type, string name, int parameters) =>
        type.GetMethods().FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameters)
        ?? throw new MissingMethodException(type.FullName, name);

    /// <summary>WindowsRuntimeSystemExtensions.AsTask(IAsyncOperation&lt;T&gt;), in-box with .NET Framework 4.5+.</summary>
    public static MethodInfo AsTaskOfOperation()
    {
        var interop = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
        var extensions = interop.GetType("System.WindowsRuntimeSystemExtensions", throwOnError: true)!;
        return extensions.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m =>
                   m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 &&
                   m.GetParameters()[0].ParameterType.IsGenericType &&
                   m.GetParameters()[0].ParameterType.GetGenericTypeDefinition().Name == "IAsyncOperation`1")
               ?? throw new MissingMethodException("WindowsRuntimeSystemExtensions.AsTask(IAsyncOperation<T>)");
    }

    public static Exception Unwrap(Exception ex)
    {
        while ((ex is TargetInvocationException || ex is AggregateException) && ex.InnerException != null) ex = ex.InnerException;
        return ex;
    }
}
