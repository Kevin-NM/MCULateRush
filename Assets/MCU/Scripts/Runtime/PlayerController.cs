using UnityEngine;

namespace MCU
{
    /// <summary>第三人稱跑步角色：走、跑、衝刺（耗體力）、跳，上坡會變慢。</summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : MonoBehaviour
    {
        public float walkSpeed = 3.6f, runSpeed = 6.5f, sprintSpeed = 9.5f;
        public float jumpSpeed = 6.5f, gravity = 22f, accel = 30f;
        public Transform cam;
        public bool controlEnabled;
        [HideInInspector] public Vector3 autoMove; // 自動測試用：世界座標方向
        [HideInInspector] public bool autoSprint;
        float stuckTime;

        [HideInInspector] public float stamina = 1f;
        [HideInInspector] public float boostTime, stunTime;
        public float Speed => new Vector2(velocity.x, velocity.z).magnitude;
        public bool Sprinting { get; private set; }
        public bool Exhausted => exhausted;

        CharacterController cc;
        Vector3 velocity;
        Vector3 groundNormal = Vector3.up;
        float animPhase;
        Transform body, legL, legR, armL, armR;
        Vector3 lastSafe;
        float safeTimer;
        bool exhausted;

        void Awake()
        {
            cc = GetComponent<CharacterController>();
            cc.height = 1.7f;
            cc.radius = 0.35f;
            cc.center = new Vector3(0, 0.88f, 0);
            cc.slopeLimit = 55f;
            cc.stepOffset = 0.45f;
            BuildVisual();
        }

        void BuildVisual()
        {
            var shirt = Mats.Lit(new Color(0.93f, 0.33f, 0.26f));
            var pants = Mats.Lit(new Color(0.18f, 0.22f, 0.35f));
            var skin = Mats.Lit(new Color(0.98f, 0.82f, 0.68f));
            var bag = Mats.Lit(new Color(0.15f, 0.45f, 0.75f));
            var hair = Mats.Lit(new Color(0.12f, 0.1f, 0.1f));

            body = new GameObject("Body").transform;
            body.SetParent(transform, false);
            Prims.Make(PrimitiveType.Capsule, body, new Vector3(0, 1.12f, 0), new Vector3(0.55f, 0.38f, 0.38f), shirt);
            var head = Prims.Make(PrimitiveType.Sphere, body, new Vector3(0, 1.62f, 0), Vector3.one * 0.36f, skin);
            Prims.Make(PrimitiveType.Sphere, head.transform, new Vector3(0, 0.18f, -0.08f), new Vector3(1.05f, 0.75f, 1.0f), hair);
            Prims.Make(PrimitiveType.Cube, body, new Vector3(0, 1.15f, -0.27f), new Vector3(0.4f, 0.48f, 0.18f), bag);
            legL = Limb(body, new Vector3(-0.13f, 0.78f, 0), 0.78f, 0.17f, pants);
            legR = Limb(body, new Vector3(0.13f, 0.78f, 0), 0.78f, 0.17f, pants);
            armL = Limb(body, new Vector3(-0.33f, 1.38f, 0), 0.62f, 0.13f, shirt);
            armR = Limb(body, new Vector3(0.33f, 1.38f, 0), 0.62f, 0.13f, shirt);
        }

        static Transform Limb(Transform parent, Vector3 pivot, float len, float thick, Material m)
        {
            var p = new GameObject("Limb").transform;
            p.SetParent(parent, false);
            p.localPosition = pivot;
            Prims.Make(PrimitiveType.Cube, p, new Vector3(0, -len / 2, 0), new Vector3(thick, len, thick), m);
            return p;
        }

        public void Teleport(Vector3 pos, Vector3 forward)
        {
            cc.enabled = false;
            transform.position = pos;
            if (forward.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(new Vector3(forward.x, 0, forward.z));
            cc.enabled = true;
            velocity = Vector3.zero;
            lastSafe = pos;
            stamina = 1f;
            boostTime = stunTime = 0;
            exhausted = false;
        }

        public void Knockback(Vector3 dir, float stun)
        {
            dir.y = 0;
            velocity = dir.normalized * 5f + Vector3.up * 2.5f;
            stunTime = Mathf.Max(stunTime, stun);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            Vector3 input = Vector3.zero;
            bool wantSprint = false, wantJump = false;
            if (controlEnabled)
            {
                input = new Vector3(Input.GetAxisRaw("Horizontal"), 0, Input.GetAxisRaw("Vertical"));
                wantSprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || Input.GetMouseButton(1);
                wantJump = Input.GetButtonDown("Jump");
            }
            if (input.sqrMagnitude > 1) input.Normalize();

            Vector3 fwd = cam ? Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 move = fwd * input.z + right * input.x;
            if (controlEnabled && autoMove.sqrMagnitude > 0.01f)
            {
                move = new Vector3(autoMove.x, 0, autoMove.z).normalized;
                wantSprint = autoSprint;
                stuckTime = Speed < 1f ? stuckTime + dt : 0;
                if (stuckTime > 0.6f) { wantJump = true; stuckTime = 0; }
            }

            boostTime = Mathf.Max(0, boostTime - dt);
            stunTime = Mathf.Max(0, stunTime - dt);

            // 體力：衝刺消耗，用完要等回復到 30% 才能再衝
            bool moving = move.sqrMagnitude > 0.01f;
            if (stamina <= 0.01f) exhausted = true;
            if (exhausted && stamina > 0.3f) exhausted = false;
            Sprinting = wantSprint && moving && !exhausted && stunTime <= 0;
            if (Sprinting && boostTime <= 0) stamina -= 0.17f * WeatherSystem.StaminaFactor * dt;
            else if (!Sprinting) stamina += (moving ? 0.09f : 0.2f) * dt;
            stamina = Mathf.Clamp01(stamina);

            float speed = Sprinting ? sprintSpeed : (input.magnitude > 0.6f || autoMove.sqrMagnitude > 0.01f ? runSpeed : walkSpeed);
            speed *= WeatherSystem.SpeedFactor; // 雨天路滑
            if (boostTime > 0) speed *= 1.3f;
            if (stunTime > 0) speed *= 0.2f;

            // 坡度：上坡減速、下坡稍快
            if (moving && cc.isGrounded)
            {
                float along = Vector3.Dot(groundNormal, move.normalized);
                speed *= along < 0 ? 1f - Mathf.Clamp01(-along * 1.8f) * 0.4f : 1f + Mathf.Clamp01(along * 1.8f) * 0.12f;
            }

            Vector3 target = move * speed;
            Vector3 hv = new Vector3(velocity.x, 0, velocity.z);
            float a = cc.isGrounded ? accel : accel * 0.35f;
            if (stunTime > 0.2f) a = 4f;
            hv = Vector3.MoveTowards(hv, target, a * dt);
            velocity.x = hv.x;
            velocity.z = hv.z;

            if (cc.isGrounded)
            {
                if (velocity.y < 0) velocity.y = -4f;
                if (wantJump && stunTime <= 0) velocity.y = jumpSpeed;
            }
            velocity.y -= gravity * dt;

            cc.Move(velocity * dt);

            if (hv.sqrMagnitude > 0.3f && stunTime <= 0.2f)
            {
                var q = Quaternion.LookRotation(hv);
                transform.rotation = Quaternion.Slerp(transform.rotation, q, 12f * dt);
            }

            // 掉出地圖或卡進地形時回到上一個安全點
            float ground = CampusMap.GroundY(transform.position);
            if (transform.position.y < ground - 3f || transform.position.y < -20f) Teleport(lastSafe + Vector3.up, transform.forward);
            safeTimer += dt;
            if (cc.isGrounded && safeTimer > 1f)
            {
                safeTimer = 0;
                lastSafe = transform.position;
            }

            Animate(dt, hv.magnitude);
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.normal.y > 0.5f) groundNormal = hit.normal;
        }

        void Animate(float dt, float spd)
        {
            animPhase += dt * Mathf.Lerp(4f, 13f, spd / sprintSpeed) * (spd > 0.3f ? 1 : 0);
            float swing = Mathf.Clamp01(spd / runSpeed) * 50f;
            float s = Mathf.Sin(animPhase);
            legL.localRotation = Quaternion.Euler(s * swing, 0, 0);
            legR.localRotation = Quaternion.Euler(-s * swing, 0, 0);
            armL.localRotation = Quaternion.Euler(-s * swing * 0.9f, 0, 0);
            armR.localRotation = Quaternion.Euler(s * swing * 0.9f, 0, 0);
            float lean = Sprinting ? 14f : spd > 1 ? 6f : 0f;
            if (stunTime > 0) lean = -18f;
            body.localRotation = Quaternion.Slerp(body.localRotation, Quaternion.Euler(lean, 0, 0), 10f * dt);
            body.localPosition = new Vector3(0, Mathf.Abs(Mathf.Cos(animPhase)) * 0.06f * Mathf.Clamp01(spd / runSpeed), 0);
        }
    }

    /// <summary>滑鼠環繞的第三人稱鏡頭，會避開牆壁。</summary>
    public class CameraRig : MonoBehaviour
    {
        public Transform target;
        public float distance = 6.5f, minDist = 2.5f, maxDist = 14f;
        public float yaw, pitch = 18f;
        public bool look = true;
        float currentDist;
        Vector3 pivot;

        void Start()
        {
            currentDist = distance;
            if (target) pivot = target.position;
        }

        public void SnapBehind()
        {
            if (!target) return;
            yaw = target.eulerAngles.y;
            pitch = 18f;
            pivot = target.position + Vector3.up * 1.6f;
            currentDist = distance;
            LateUpdate();
        }

        void LateUpdate()
        {
            if (!target) return;
            if (look && Cursor.lockState == CursorLockMode.Locked)
            {
                yaw += Input.GetAxis("Mouse X") * 3f;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 2.2f, -15f, 70f);
            }
            if (look)
            {
                // 鍵盤也能轉鏡頭（Q/E），方便觸控板
                if (Input.GetKey(KeyCode.Q)) yaw -= 120f * Time.deltaTime;
                if (Input.GetKey(KeyCode.E)) yaw += 120f * Time.deltaTime;
                distance = Mathf.Clamp(distance - Input.mouseScrollDelta.y * 0.8f, minDist, maxDist);
            }
            pivot = Vector3.Lerp(pivot, target.position + Vector3.up * 1.6f, 1 - Mathf.Exp(-15f * Time.deltaTime));
            var rot = Quaternion.Euler(pitch, yaw, 0);
            float want = distance;
            if (Physics.SphereCast(pivot, 0.3f, rot * Vector3.back, out var hit, distance, ~(1 << GameManager.LayerMinimap | 1 << 2), QueryTriggerInteraction.Ignore))
                want = Mathf.Max(0.8f, hit.distance - 0.1f);
            currentDist = want < currentDist ? want : Mathf.Lerp(currentDist, want, 1 - Mathf.Exp(-4f * Time.deltaTime));
            transform.position = pivot + rot * Vector3.back * currentDist;
            transform.rotation = rot;
        }
    }
}
