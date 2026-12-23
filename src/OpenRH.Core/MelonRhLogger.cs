using MelonLoader;
using OpenRH.API.Diagnostics;

namespace OpenRH.Core;

internal sealed class MelonRhLogger : IRhLogger
{
    private readonly MelonLogger.Instance _inner;

    public MelonRhLogger(string scope)
    {
        _inner = new MelonLogger.Instance(scope);
    }

    public void Info(string message) => _inner.Msg(message);
    public void Warn(string message) => _inner.Warning(message);
    public void Error(string message) => _inner.Error(message);
    public void Debug(string message)
    {
        if (MelonDebug.IsEnabled())
        {
            _inner.Msg($"[DBG] {message}");
        }
    }
}
