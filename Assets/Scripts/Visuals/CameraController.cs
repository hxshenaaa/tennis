using UnityEngine;

namespace AceRally.Visuals
{
    /// <summary>
    /// Broadcast behind-player 3D camera automatically oriented for Host (+Z) or Client (-Z),
    /// with gentle Z-depth breathing so advancing to the net vs defending behind the baseline
    /// conveys tangible 3D court depth while keeping the whole court readable.
    /// </summary>
    public class CameraController : MonoBehaviour
    {
        public Camera Cam { get; private set; }
        public int SideIndex { get; private set; } // 0 = South looking +Z, 1 = North looking -Z

        private float _shakeTimer;
        private float _shakeAmp;
        private float _titleOrbitTime;

        private void Awake()
        {
            Cam = GetComponent<Camera>();
            if (Cam == null)
            {
                Cam = gameObject.AddComponent<Camera>();
            }
            Cam.fieldOfView = 50f;
            Cam.nearClipPlane = 0.2f;
            Cam.farClipPlane = 280f;
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = new Color(0.95f, 0.56f, 0.42f);
            SetSide(0);
        }

        public void SetSide(int playerIndex, bool snap = true)
        {
            SideIndex = playerIndex == 1 ? 1 : 0;
            if (!snap) return;
            float sideSign = SideIndex == 0 ? -1f : 1f;
            transform.position = new Vector3(0f, 10.4f, sideSign * 24.6f);
            transform.LookAt(new Vector3(0f, 0.6f, sideSign * 1.5f));
        }

        public void UpdateTitleCamera(float dt, Vector3 lookFocus)
        {
            _titleOrbitTime += dt;
            float angleDeg = Mathf.Sin(_titleOrbitTime * 0.28f) * 16f;
            float rad = angleDeg * Mathf.Deg2Rad;
            float radius = 26.8f + Mathf.Cos(_titleOrbitTime * 0.42f) * 1.1f;
            float height = 11.2f + Mathf.Sin(_titleOrbitTime * 0.35f) * 0.6f;
            Vector3 desired = new Vector3(Mathf.Sin(rad) * radius, height, -Mathf.Cos(rad) * radius);
            transform.position = Vector3.Lerp(transform.position, desired, 1f - Mathf.Exp(-4.5f * dt));
            transform.LookAt(new Vector3(lookFocus.x * 0.16f, 0.2f, -2.4f));
        }

        public void AddImpactShake(float intensity)
        {
            _shakeAmp = Mathf.Max(_shakeAmp, intensity);
            _shakeTimer = 0.14f;
        }

        public void UpdateCamera(float dt, Vector3 localPlayerPos)
        {
            float sideSign = SideIndex == 0 ? -1f : 1f;
            // Depth offset when rushing net vs defending deep behind baseline.
            float depthShift = (Mathf.Abs(localPlayerPos.z) - 11.5f) * 0.28f;
            Vector3 desiredPos = new Vector3(
                localPlayerPos.x * 0.34f,
                10.4f + depthShift * 0.12f,
                sideSign * (24.6f + depthShift));

            Vector3 lookTarget = new Vector3(
                localPlayerPos.x * 0.14f,
                0.6f,
                sideSign * (1.5f + depthShift * 0.20f));

            transform.position = Vector3.Lerp(transform.position, desiredPos, 1f - Mathf.Exp(-7.5f * dt));
            Vector3 currentPos = transform.position;
            if (_shakeTimer > 0f)
            {
                _shakeTimer -= dt;
                float s = _shakeAmp * (_shakeTimer / 0.14f);
                currentPos += Random.insideUnitSphere * s;
            }
            transform.position = currentPos;
            transform.LookAt(lookTarget);
        }
    }
}
