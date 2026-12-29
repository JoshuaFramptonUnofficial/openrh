// OpenRH gives places as System.Numerics.Vector3, so that it needs nothing of the game. These turn them into
// Unity's kind and back.
internal static class UnityConversions
{
    public static UnityEngine.Vector3 ToUnity(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    public static System.Numerics.Vector3 ToNumerics(this UnityEngine.Vector3 v) => new(v.x, v.y, v.z);
}
