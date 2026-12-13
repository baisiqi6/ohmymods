using System.Collections;

namespace BepInEx.Unity.IL2CPP.Utils.Collections;

internal static class MonoCoroutineCompat
{
    internal static IEnumerator WrapToIl2Cpp(this IEnumerator routine) => routine;
}
