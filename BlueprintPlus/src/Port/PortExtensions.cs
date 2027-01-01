using UnityEngine;

namespace BlueprintTweaks
{
    public static class Extensions
    {
        public static bool Approximately(this Quaternion quatA, Quaternion value, float acceptableRange = 0.01f)
        {
            float dot = Mathf.Abs(Quaternion.Dot(quatA, value));
            return 1f - dot < acceptableRange;
        }

        public static Vector2 Rotate(this Vector2 v, float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            float sin = Mathf.Sin(radians);
            float cos = Mathf.Cos(radians);

            return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
        }

        public static bool IsOnEdgeOfGratBox(this BPGratBox box, Vector3 pos, int segmentCount)
        {
            pos.Normalize();
            float y = pos.y;

            if (y > 0.999999f)
            {
                return box.w >= 1.5707864f;
            }

            if (y < -0.999999f)
            {
                return box.y <= -1.5707864f;
            }

            float latitudeRad = Mathf.Asin(y);
            float longitudeRad = Mathf.Atan2(pos.x, -pos.z);
            return box.IsOnEdgeOfGratBox(longitudeRad, latitudeRad, segmentCount);
        }

        public static bool IsOnEdgeOfGratBox(this BPGratBox box, float longitudeRad, float latitudeRad, int segmentCount)
        {
            float latitudeStep = BlueprintUtils.GetLatitudeRadPerGrid(segmentCount);
            float longitudeStep = BlueprintUtils.GetLongitudeRadPerGrid(latitudeRad, segmentCount);

            BPGratBox innerBox = new BPGratBox(
                box.x + longitudeStep,
                box.y + latitudeStep,
                box.z - longitudeStep,
                box.w - latitudeStep);

            return !innerBox.InGratBox(longitudeRad, latitudeRad);
        }
    }
}
