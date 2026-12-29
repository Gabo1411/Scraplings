using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>Piezas de la sala que cambian con la hora del día (las crea RoomBuilder y las maneja RoomLighting).</summary>
    public class RoomParts
    {
        public const int SwitchLayer = 10;                 // capa propia del interruptor (el cursor lo distingue de criaturas y pelota)

        public Material SkyMat, StarsMat, FloorShadeMat, LampBulbMat, SwitchPlateMat, SwitchLedMat, SwitchGlowMat, DustMat;
        public GameObject Moon;
        public Light FloorLight, LampLight;
        public float FloorLightBase = 1f;
        public Renderer[] LampRenderers;                   // lo que se ve de la lámpara: se esconde cuando la cámara está por encima
        public float LampShadeY;                           // altura del borde de arriba de la pantalla
        public Transform SwitchRocker;
        public Collider SwitchCollider;
    }

    /// <summary>
    /// Ciclo de día y noche de la sala. De día entra el sol por la ventana (naranja al amanecer y al atardecer); de noche entra la
    /// luna, el cielo se oscurece y salen las estrellas. Al anochecer se prende solo el foco que cuelga sobre la mesa; el interruptor
    /// del borde de la mesa lo apaga y lo prende cuando quieras (también la tecla L). La hora sigue el reloj real, o pasa más rápido.
    /// </summary>
    public class RoomLighting : MonoBehaviour
    {
        public enum TimeMode { Real, Fast, Manual }

        public const float Sunrise = 6.5f, Sunset = 19.5f;
        const float FastDaySeconds = 240f;                 // un día entero cada 4 minutos en modo rápido
        const float LampIntensity = 3.4f;
        const string ModePref = "time.mode";

        /// <summary>Para pruebas y capturas: si no es negativa, fija la hora (0..24).</summary>
        public static float HourOverride = -1f;
        public static void SetHour(float hour) { HourOverride = hour; }

        public static TimeMode Mode
        {
            // En la web no está "Pruebas": la hora es siempre la del reloj (aunque haya quedado otra guardada de antes).
            get => WebBridge.IsWeb ? TimeMode.Real : (TimeMode)Mathf.Clamp(PlayerPrefs.GetInt(ModePref, 0), 0, 2);
            set { PlayerPrefs.SetInt(ModePref, (int)value); }
        }

        public static string ModeLabel(TimeMode m) => m == TimeMode.Real ? "real" : m == TimeMode.Fast ? "rápida" : "a mano";

        const string HourPref = "time.hour";
        /// <summary>La hora fija del modo "a mano" (0..24).</summary>
        public static float ManualHour
        {
            get => Mathf.Clamp(PlayerPrefs.GetFloat(HourPref, 13f), 0f, 24f);
            set { PlayerPrefs.SetFloat(HourPref, Mathf.Clamp(value, 0f, 24f)); }
        }

        public static string HourText(float hour)
        {
            int total = Mathf.RoundToInt(Mathf.Repeat(hour, 24f) * 60f) % 1440;
            return $"{total / 60:00}:{total % 60:00}";
        }

        /// <summary>Luz del día (0 = noche cerrada, 1 = pleno día) para una hora. Pura: se usa también en las pruebas.</summary>
        public static float DaylightAt(float hour)
        {
            float dawn = Smooth(Sunrise - 0.7f, Sunrise + 0.7f, hour);
            float dusk = 1f - Smooth(Sunset - 0.7f, Sunset + 0.7f, hour);
            return dawn * dusk;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        RoomParts p;
        Light sun;
        Camera cam;
        float fastHour = -1f;
        bool lampWanted, wasDark, started, switchHover;
        float lampLevel, rockerT;

        public float Hour { get; private set; }
        public float Daylight { get; private set; }
        public bool IsDark => Daylight < 0.35f;
        public bool LampOn => lampWanted;
        public float LampLevel => lampLevel;

        public static RoomLighting Create(Transform parent, Light sun, Camera cam)
        {
            var go = new GameObject("RoomLighting");
            go.transform.SetParent(parent, false);
            var rl = go.AddComponent<RoomLighting>();
            rl.p = RoomBuilder.Parts;
            rl.sun = sun;
            rl.cam = cam;
            rl.Tick(0f);                                   // ya con la hora y las luces puestas desde el primer cuadro
            return rl;
        }

        void Update() { Tick(Time.deltaTime); }

        float CurrentHour(float dt)
        {
            if (HourOverride >= 0f) return HourOverride;
            switch (Mode)
            {
                case TimeMode.Manual: return ManualHour;
                case TimeMode.Fast:
                    if (fastHour < 0f) fastHour = (float)System.DateTime.Now.TimeOfDay.TotalHours;
                    fastHour = Mathf.Repeat(fastHour + dt * 24f / FastDaySeconds, 24f);
                    return fastHour;
                default:
                    fastHour = -1f;
                    return (float)System.DateTime.Now.TimeOfDay.TotalHours;
            }
        }

        /// <summary>Un paso: avanza la hora y pone el sol, el cielo, el ambiente y las lámparas.</summary>
        public void Tick(float dt)
        {
            if (p == null) return;
            Hour = CurrentHour(dt);
            Daylight = DaylightAt(Hour);
            ApplyOutdoor(Hour, Daylight);

            // El foco se prende solo al anochecer y se apaga al amanecer; el interruptor lo cambia cuando uno quiere.
            bool dark = IsDark;
            if (!started) { started = true; lampWanted = dark; lampLevel = dark ? 1f : 0f; rockerT = lampWanted ? 1f : 0f; wasDark = dark; }
            else if (dark != wasDark) { wasDark = dark; lampWanted = dark; }

            float step = dt <= 0f ? 1f : dt * 5f;
            lampLevel = Mathf.MoveTowards(lampLevel, lampWanted ? 1f : 0f, step);
            rockerT = Mathf.MoveTowards(rockerT, lampWanted ? 1f : 0f, dt <= 0f ? 1f : dt * 10f);
            ApplyLamp();
            ApplySwitchVisual();
        }

        void ApplyOutdoor(float h, float d)
        {
            float t = Mathf.Clamp01((h - Sunrise) / (Sunset - Sunrise));
            float elevation = Mathf.Sin(t * Mathf.PI);
            float pitch = Mathf.Lerp(9f, 30f, elevation);              // hasta 30°: así el sol de mediodía todavía entra por la ventana y llega a la mesa
            float yaw = Mathf.Lerp(62f, 104f, t);

            Color sunCol = Color.Lerp(new Color(1f, 0.50f, 0.20f), new Color(1f, 0.90f, 0.72f), Smooth(0f, 0.45f, elevation));
            float sunInt = Mathf.Lerp(1.3f, 1.35f, Smooth(0f, 0.5f, elevation));
            var moonCol = new Color(0.50f, 0.60f, 1f);
            const float moonInt = 0.32f;

            if (sun != null)
            {
                // El sol domina hasta casi el final del atardecer (así el crepúsculo se ve dorado y no gris); la luna toma el relevo.
                float k = Smooth(0.04f, 0.6f, d);
                sun.color = Color.Lerp(moonCol, sunCol, k);
                sun.intensity = Mathf.Lerp(moonInt, sunInt, k);
                sun.transform.rotation = Quaternion.Slerp(Quaternion.Euler(34f, 96f, 0f), Quaternion.Euler(pitch, yaw, 0f), k);
            }

            // El ambiente pasa de azul de noche a cálido de día; en el crepúsculo se le suma un tono dorado.
            Color glow = new Color(0.14f, 0.06f, 0.0f) * (4f * d * (1f - d));
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.Lerp(new Color(0.20f, 0.24f, 0.42f), new Color(0.68f, 0.60f, 0.52f), d) + glow;
            RenderSettings.ambientEquatorColor = Color.Lerp(new Color(0.14f, 0.16f, 0.29f), new Color(0.56f, 0.46f, 0.37f), d) + glow;
            RenderSettings.ambientGroundColor = Color.Lerp(new Color(0.06f, 0.06f, 0.11f), new Color(0.30f, 0.21f, 0.15f), d) + glow * 0.5f;
            // El polvo del rayo de sol casi no se ve de noche.
            if (p.DustMat != null) p.DustMat.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.12f, 1f, d));

            // Cielo: azul de día, naranja en el atardecer, azul oscuro de noche, con estrellas y luna.
            if (p.SkyMat != null)
            {
                Color sky = Color.Lerp(new Color(0.07f, 0.09f, 0.20f), Color.white, d);
                float twilight = 4f * d * (1f - d);
                p.SkyMat.color = Color.Lerp(sky, new Color(1f, 0.62f, 0.45f), twilight * 0.55f);
            }
            float night = 1f - d;
            if (p.StarsMat != null) p.StarsMat.color = new Color(1f, 1f, 1f, night * night);
            if (p.Moon != null) p.Moon.SetActive(d < 0.6f);

            // Lámpara de pie: de día apagada, de noche encendida (una luz cálida y suave que acompaña).
            if (p.FloorLight != null) p.FloorLight.intensity = p.FloorLightBase * Smooth(0f, 0.8f, night);
            if (p.FloorShadeMat != null)
            {
                float k = Mathf.Lerp(0.12f, 1f, Smooth(0f, 0.8f, night));
                p.FloorShadeMat.SetColor("_EmissionColor", new Color(0.98f, 0.84f, 0.60f) * 0.9f * k);
                p.FloorShadeMat.color = Color.Lerp(new Color(0.55f, 0.50f, 0.42f), new Color(0.98f, 0.84f, 0.60f), k);
            }
        }

        void ApplyLamp()
        {
            if (p.LampLight != null)
            {
                p.LampLight.intensity = LampIntensity * lampLevel;
                p.LampLight.enabled = lampLevel > 0.005f;
            }
            if (p.LampBulbMat != null)
            {
                var c = new Color(1f, 0.88f, 0.62f);
                p.LampBulbMat.SetColor("_EmissionColor", c * Mathf.Lerp(0.05f, 2.2f, lampLevel));
                p.LampBulbMat.color = Color.Lerp(new Color(0.55f, 0.50f, 0.42f), c, lampLevel);
            }
            // Si la pantalla quedara entre la cámara y la mesa (mirando desde arriba) taparía la vista: se esconde (la luz sigue ahí).
            if (p.LampRenderers != null && cam != null)
            {
                bool show = !LampBlocksView(cam.transform.position, p.LampShadeY - 0.7f);
                foreach (var r in p.LampRenderers) if (r != null && r.enabled != show) r.enabled = show;
            }
        }

        /// <summary>
        /// ¿La lámpara (a la altura lampY, sobre el centro de la mesa) queda en el camino entre la cámara y la mesa? Solo pasa con la
        /// cámara más alta que la lámpara y mirando hacia ella: de lado o desde abajo la lámpara se ve normal.
        /// </summary>
        public static bool LampBlocksView(Vector3 camPos, float lampY, float tableY = 2f, float radius = 6f)
        {
            if (camPos.y <= lampY) return false;
            float t = (camPos.y - lampY) / (camPos.y - tableY);                 // por dónde cruza el rayo cámara → centro de la mesa
            float x = camPos.x * (1f - t), z = camPos.z * (1f - t);
            return x * x + z * z < radius * radius;
        }

        void ApplySwitchVisual()
        {
            if (p.SwitchRocker != null)
                p.SwitchRocker.localRotation = Quaternion.Euler(Mathf.Lerp(-16f, 16f, Mathf.SmoothStep(0f, 1f, rockerT)), 0f, 0f);
            if (p.SwitchPlateMat != null)
                p.SwitchPlateMat.color = switchHover ? new Color(0.50f, 0.72f, 0.62f) : new Color(0.30f, 0.45f, 0.40f);
            // El piloto brilla fuerte con la luz apagada (así se encuentra de noche) y casi nada con la luz prendida.
            if (p.SwitchLedMat != null)
            {
                float k = Mathf.Lerp(1f, 0.3f, lampLevel);
                if (switchHover) k = Mathf.Min(1f, k + 0.35f);
                p.SwitchLedMat.color = new Color(1f * k + 0.1f, 0.68f * k + 0.05f, 0.25f * k, 1f);
            }
            // Halo: más fuerte cuanto más oscuro está y con la luz apagada; con la luz prendida casi no se nota.
            if (p.SwitchGlowMat != null)
                p.SwitchGlowMat.color = new Color(1f, 0.62f, 0.2f, (1f - lampLevel) * Mathf.Lerp(0.10f, 0.55f, 1f - Daylight));
        }

        // ------------------------------------------------------------------ Interruptor

        /// <summary>¿El rayo (el del cursor) pega en el interruptor del borde de la mesa?</summary>
        public bool RaySwitch(Ray ray)
        {
            if (p == null || p.SwitchCollider == null) return false;
            return p.SwitchCollider.Raycast(ray, out _, 400f);
        }

        public void SetSwitchHover(bool hover) { switchHover = hover; }

        /// <summary>Prende o apaga el foco de la mesa.</summary>
        public void Toggle() { lampWanted = !lampWanted; }

        public void SetMode(TimeMode m)
        {
            Mode = m;
            fastHour = -1f;
            HourOverride = -1f;
        }

        /// <summary>Fija la hora a mano (pasa al modo "a mano"): sirve para ver el día o la noche cuando se quiera.</summary>
        public void SetManualHour(float hour)
        {
            ManualHour = hour;
            SetMode(TimeMode.Manual);
        }

        /// <summary>Atajo: si ahora es de noche pasa a mediodía; si es de día, a medianoche (para probar la sala de noche y de día).</summary>
        public bool JumpDayNight()
        {
            bool toNight = !IsDark;
            SetManualHour(toNight ? 23f : 13f);
            Tick(0f);
            return toNight;
        }

        /// <summary>Pasa al siguiente modo de hora (real, rápida, a mano) y devuelve el nuevo.</summary>
        public TimeMode NextMode()
        {
            var next = (TimeMode)(((int)Mode + 1) % 3);
            SetMode(next);
            return next;
        }
    }
}
