using System.Reflection;
using OpenRH.API;
using OpenRH.API.Diagnostics;

namespace OpenRH.Core;

/// <summary>
/// Forwards Unity's callbacks to the modules that override them. Each module and callback has its own
/// fault guard. The per-frame callbacks do not allocate.
/// </summary>
internal sealed class ModuleDispatcher
{
    private readonly IRhLogger _logger;
    private readonly List<Callback> _update = new();
    private readonly List<Callback> _fixedUpdate = new();
    private readonly List<Callback> _lateUpdate = new();
    private readonly List<Callback> _gui = new();
    private readonly List<SceneCallback> _sceneLoaded = new();
    private readonly List<SceneCallback> _sceneUnloaded = new();

    public ModuleDispatcher(IRhLogger logger) => _logger = logger;

    public void Add(string moduleId, OpenRhModule module)
    {
        AddFrame(_update, moduleId, module, nameof(OpenRhModule.OnUpdate), module.OnUpdate);
        AddFrame(_fixedUpdate, moduleId, module, nameof(OpenRhModule.OnFixedUpdate), module.OnFixedUpdate);
        AddFrame(_lateUpdate, moduleId, module, nameof(OpenRhModule.OnLateUpdate), module.OnLateUpdate);
        AddFrame(_gui, moduleId, module, nameof(OpenRhModule.OnGui), module.OnGui);
        AddScene(_sceneLoaded, moduleId, module, nameof(OpenRhModule.OnSceneLoaded), module.OnSceneLoaded);
        AddScene(_sceneUnloaded, moduleId, module, nameof(OpenRhModule.OnSceneUnloaded), module.OnSceneUnloaded);
    }

    public void Update() => Run(_update);
    public void FixedUpdate() => Run(_fixedUpdate);
    public void LateUpdate() => Run(_lateUpdate);
    public void Gui() => Run(_gui);
    public void SceneLoaded(int buildIndex, string sceneName) => Run(_sceneLoaded, buildIndex, sceneName);
    public void SceneUnloaded(int buildIndex, string sceneName) => Run(_sceneUnloaded, buildIndex, sceneName);

    private static void Run(List<Callback> callbacks)
    {
        for (var i = 0; i < callbacks.Count; i++)
        {
            callbacks[i].Run();
        }
    }

    private static void Run(List<SceneCallback> callbacks, int buildIndex, string sceneName)
    {
        for (var i = 0; i < callbacks.Count; i++)
        {
            callbacks[i].Run(buildIndex, sceneName);
        }
    }

    private void AddFrame(List<Callback> list, string moduleId, OpenRhModule module, string method, Action action)
    {
        if (Overrides(module, method))
        {
            list.Add(new Callback($"{moduleId}.{method}", action, _logger));
        }
    }

    private void AddScene(List<SceneCallback> list, string moduleId, OpenRhModule module, string method, Action<int, string> action)
    {
        if (Overrides(module, method))
        {
            list.Add(new SceneCallback($"{moduleId}.{method}", action, _logger));
        }
    }

    // GetMethods, because a module may also declare its own overload of the same name.
    private static bool Overrides(OpenRhModule module, string method) =>
        module.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Any(m => m.Name == method
                && m.DeclaringType != typeof(OpenRhModule)
                && m.GetBaseDefinition().DeclaringType == typeof(OpenRhModule));

    private sealed class Callback
    {
        private readonly string _name;
        private readonly Action _action;
        private readonly Action _guarded;
        private readonly IRhLogger _logger;
        private readonly RhFaultGuard _guard;
        private bool _firstErrorLogged;

        public Callback(string name, Action action, IRhLogger logger)
        {
            _name = name;
            _action = action;
            _guarded = Invoke;
            _logger = logger;
            _guard = new RhFaultGuard(name, onTrip: logger.Error);
        }

        public void Run() => _guard.Run(_guarded);

        private void Invoke()
        {
            try
            {
                _action();
            }
            catch (Exception ex) when (!_firstErrorLogged)
            {
                // The guard only reports the message, and only after several errors in a row.
                _firstErrorLogged = true;
                _logger.Warn($"{_name} threw: {ex}");
                throw;
            }
        }
    }

    private sealed class SceneCallback
    {
        private readonly Callback _inner;
        private int _buildIndex;
        private string _sceneName = string.Empty;

        public SceneCallback(string name, Action<int, string> action, IRhLogger logger)
        {
            _inner = new Callback(name, () => action(_buildIndex, _sceneName), logger);
        }

        public void Run(int buildIndex, string sceneName)
        {
            (_buildIndex, _sceneName) = (buildIndex, sceneName);
            _inner.Run();
        }
    }
}
