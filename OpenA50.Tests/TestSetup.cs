using System.Runtime.CompilerServices;

namespace OpenA50.Tests;

internal static class TestSetup
{
    /// <summary>测试里的断言用中文文字，和 Windows 的语言无关。</summary>
    [ModuleInitializer]
    internal static void Init() => L.Apply("zh");
}
