using System;
using System.Collections;
using UnityEngine;

namespace walljump
{
    // Duckov 로더가 찾는 엔트리포인트: walljump.ModBehaviour
    public class ModBehaviour : Duckov.Modding.ModBehaviour
    {
        protected override void OnAfterSetup()
        {
            try
            {
                Debug.Log("[walljump] OnAfterSetup 호출됨");

                GameObject go = new GameObject("walljumpRoot");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<walljumpController>();

                Debug.Log("[walljump] walljump 컨트롤러 추가 완료");
            }
            catch (Exception ex)
            {
                Debug.Log("[walljump] 초기화 예외: " + ex);
            }
        }
    }

    public class walljumpController : MonoBehaviour
    {
        // ==== 설정값 ====

        // 넘기 키 : 스페이스바
        [SerializeField] private KeyCode _walljumpKey = KeyCode.Space;

        // 장애물까지 최대 거리
        [SerializeField] private float _maxObstacleDistance = 3.0f;

        // 넘을 수 있는 최소/최대 높이 (발 기준)
        [SerializeField] private float _minwalljumpHeight = 0.1f;
        [SerializeField] private float _maxwalljumpHeight = 10.0f;

        // 장애물 반대편으로 기본적으로 얼마나 더 나갈지
        [SerializeField] private float _landingForwardOffset = 0.6f;

        // “막혀 있으면 조금 더 앞으로” 탐색
        [SerializeField] private float _extraForwardStep = 0.4f;
        [SerializeField] private int _extraForwardMaxSteps = 3;

        // 장애물 찾기용 스피어캐스트
        [SerializeField] private float _obstacleSphereRadius = 0.45f;
        [SerializeField] private float _obstacleCastHeight = 0.6f;

        // 바닥 찾기용 레이
        [SerializeField] private float _groundRaycastHeight = 2.0f;
        [SerializeField] private float _groundRaycastDistance = 5f;

        // 플레이어 캡슐 기본값
        [SerializeField] private float _capsuleRadius = 0.35f;
        [SerializeField] private float _capsuleHeight = 1.7f;

        // 어떤 레이어를 장애물/바닥으로 볼지 (기본: 전부)
        [SerializeField] private LayerMask _collisionMask = ~0;

        // 내부 상태
        private float _currentGroundOffset = 1.0f;
        private bool _iswalljumping;

        private void Update()
        {
            if (_iswalljumping)
                return;

            if (!Input.GetKeyDown(_walljumpKey))
                return;

            Trywalljump();
        }

        private void Trywalljump()
        {
            CharacterMainControl player = CharacterMainControl.Main;
            if (player == null)
                return;

            Transform playerTr = player.transform;
            Vector3 playerPos = playerTr.position;

            // === 1. 마우스 커서 기준으로 방향 계산 ===
            Vector3 forward = GetAimDirection(playerPos);
            if (forward.sqrMagnitude < 0.0001f)
            {
                // 마우스 월드 좌표를 못 구했으면 캐릭터 정면으로 대체
                forward = playerTr.forward;
            }

            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
                return;
            forward.Normalize();

            // 현재 발-바닥 간 거리
            UpdateCurrentGroundOffset(playerPos);
            float playerFeetY = playerPos.y - _currentGroundOffset;

            // === 2. 장애물 찾기 (SphereCastAll) ===
            Vector3 castOrigin = playerPos + Vector3.up * _obstacleCastHeight;

            RaycastHit[] hits = Physics.SphereCastAll(
                castOrigin,
                _obstacleSphereRadius,
                forward,
                _maxObstacleDistance,
                _collisionMask,
                QueryTriggerInteraction.Ignore
            );

            if (hits == null || hits.Length == 0)
                return;

            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            RaycastHit obstacleHit = default(RaycastHit);
            Collider obstacleCollider = null;
            bool found = false;

            foreach (RaycastHit h in hits)
{
    Collider col = h.collider;
    if (col == null)
        continue;

    string colName  = col.name;
    string rootName = col.transform.root != null ? col.transform.root.name : string.Empty;

    // 너무 가까운 히트(거의 겹친 상태)는 패스
    if (h.distance < 0.05f)
        continue;

    // 자기 자신(플레이어) 루트는 무시
    if (col.transform.root == playerTr.root)
    {
        Debug.Log("[walljump] 자기 캐릭터 콜라이더 무시: " + colName);
        continue;
    }

    // 이름으로 바로 걸러내는 것들 (콜라이더 이름 + 루트 이름 둘 다 검사)
    if (IsIgnoredByName(colName) || IsIgnoredByName(rootName))
    {
        Debug.Log($"[walljump] 이름 필터로 무시: col={colName}, root={rootName}");
        continue;
    }

    // 바닥/천장(위쪽을 향한 면)은 장애물 취급 안 함
    Vector3 n = h.normal;
    n.Normalize();
    float upDot = Vector3.Dot(n, Vector3.up);
    if (upDot > 0.7f)
    {
        Debug.Log("[walljump] 바닥/천장으로 판단, 스킵: " + colName);
        continue;
    }

    // 높이 체크
    float obstacleTopY = col.bounds.max.y;
    float height = obstacleTopY - playerFeetY;

    Debug.Log(string.Format(
        "[walljump] 후보 장애물: col={0}, root={1}, dist={2:F2}, height={3:F2}, upDot={4:F2}",
        colName, rootName, h.distance, height, upDot));

    if (height < _minwalljumpHeight || height > _maxwalljumpHeight)
        continue;

    // ★ 담 이름 판단도 콜라이더 이름 + 루트 이름 둘 다 검사
    if (!(IswalljumpableByName(colName) || IswalljumpableByName(rootName)))
    {
        Debug.Log("[walljump] 높이는 맞지만 담 이름이 아니라서 스킵: col=" + colName + ", root=" + rootName);
        continue;
    }

    obstacleHit = h;
    obstacleCollider = col;
    found = true;
    Debug.Log("[walljump] 담 선택: col=" + colName + ", root=" + rootName);
    break;
            }

            if (!found || obstacleCollider == null)
            {
                Debug.Log("[walljump] 조건에 맞는 담을 찾지 못함");
                return;
            }

            // === 3. 기본 착지 위치 계산 ===

            Vector3 hitPointFlat = obstacleHit.point;
            hitPointFlat.y = playerPos.y;
            float forwardDistance = Vector3.Dot(hitPointFlat - playerPos, forward);
            if (forwardDistance < 0f)
                forwardDistance = 0f;

            float baseForwardDistance = forwardDistance + _landingForwardOffset;
            baseForwardDistance = Mathf.Clamp(baseForwardDistance, 0.8f, 1.8f);

            Vector3 groundCheckBase = playerPos + forward * baseForwardDistance;

            Vector3 groundRayStart = groundCheckBase + Vector3.up * _groundRaycastHeight;

            if (!Physics.Raycast(
                    groundRayStart,
                    Vector3.down,
                    out RaycastHit groundHit,
                    _groundRaycastDistance,
                    _collisionMask,
                    QueryTriggerInteraction.Ignore))
            {
                Debug.Log("[walljump] 반대편 바닥 없음, 낙사 방지로 패스");
                return;
            }

            Vector3 landingGroundPoint = groundHit.point;
            Vector3 baseTargetPosition = landingGroundPoint + Vector3.up * _currentGroundOffset;

            // === 4. 착지 공간 비어 있는 위치 찾기 ===
            if (!TryFindFreeLandingPosition(playerTr, baseTargetPosition, forward, out Vector3 bestTarget))
            {
                Debug.Log("[walljump] 착지 가능한 빈 공간을 찾지 못해 패스");
                return;
            }

            Debug.Log($"[walljump] walljumpMove from {playerTr.position} to {bestTarget}");
            StartCoroutine(walljumpMove(playerTr, bestTarget));
        }

        // 화면상의 마우스 커서가 가리키는 월드 위치를 기준으로 방향 계산
        private Vector3 GetAimDirection(Vector3 origin)
        {
            Camera cam = Camera.main;
            if (cam == null)
                return Vector3.zero;

            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            Plane plane = new Plane(Vector3.up, new Vector3(0f, origin.y, 0f));
            float enter;
            if (plane.Raycast(ray, out enter))
            {
                Vector3 hitPos = ray.GetPoint(enter);
                Vector3 dir = hitPos - origin;
                dir.y = 0f;
                return dir;
            }

            return Vector3.zero;
        }

        // 이름으로 "무조건 제외"할 콜라이더들
        private bool IsIgnoredByName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return true;

            if (name.Contains("FowBlock") || name.Contains("FOW"))
                return true;

            if (name.Contains("Terrain"))
                return true;

            if (name.StartsWith("Area") || name.Contains("Area_"))
                return true;

            // 캐릭터, 적 등
            if (name.Contains("Character"))
                return true;

            return false;
        }

        // 이름으로 "진짜 담/엄폐물"인지 판단
        private bool IswalljumpableByName(string name)
{
    if (string.IsNullOrEmpty(name))
        return false;

    // 기존 철조망 / 모래주머니
    if (name.Contains("BarbedWire"))
        return true;
    if (name.Contains("Sandbag"))
        return true;

    // 새로 추가: 반 높이 엄폐물
    if (name.Contains("HalfObsticles") || name.Contains("HalfObstacles"))
        return true;

    // ★ 에어월도 허용
    if (name.Contains("AirWall"))
        return true;
	
	// 오타/변형까지 같이 처리
    if (name.Contains("Obsticle") || name.Contains("Obstacle"))
        return true;

    // 기타 커버류
    if (name.Contains("Cover"))
        return true;
    if (name.Contains("Fence"))
        return true;
    if (name.Contains("Barricade") || name.Contains("Barrier"))
        return true;

    return false;
        }

        private bool TryFindFreeLandingPosition(Transform playerTr, Vector3 baseTarget, Vector3 forward, out Vector3 result)
        {
            float radius = _capsuleRadius;
            float heightCapsule = _capsuleHeight;

            CapsuleCollider playerCapsule = playerTr.GetComponentInChildren<CapsuleCollider>();
            if (playerCapsule != null)
            {
                radius = playerCapsule.radius;
                heightCapsule = playerCapsule.height;
            }

            for (int i = 0; i <= _extraForwardMaxSteps; i++)
            {
                float extra = _extraForwardStep * i;
                Vector3 candidateCenter = baseTarget + forward * extra;

                Vector3 capsuleBottom = candidateCenter + Vector3.up * radius;
                float topOffset = Mathf.Max(heightCapsule - radius * 2f, 0.1f);
                Vector3 capsuleTop = capsuleBottom + Vector3.up * topOffset;

                bool blocked = Physics.CheckCapsule(
                    capsuleBottom,
                    capsuleTop,
                    radius,
                    _collisionMask,
                    QueryTriggerInteraction.Ignore
                );

                if (!blocked)
                {
                    // 바닥 다시 보정
                    Vector3 groundRayStart = candidateCenter + Vector3.up * _groundRaycastHeight;
                    if (Physics.Raycast(
                            groundRayStart,
                            Vector3.down,
                            out RaycastHit groundHit,
                            _groundRaycastDistance,
                            _collisionMask,
                            QueryTriggerInteraction.Ignore))
                    {
                        float groundY = groundHit.point.y;
                        candidateCenter.y = groundY + _currentGroundOffset;
                    }

                    result = candidateCenter;
                    Debug.Log(string.Format("[walljump] 착지 위치 확정 (step={0}, extra={1:F2})", i, extra));
                    return true;
                }
            }

            result = baseTarget;
            return false;
        }

        private IEnumerator walljumpMove(Transform playerTr, Vector3 targetPosition)
        {
            _iswalljumping = true;

            Vector3 from = playerTr.position;
            float duration = 0.15f;
            float t = 0f;

            Rigidbody rb = playerTr.GetComponentInChildren<Rigidbody>();
            bool hadRigidbody = rb != null;
            bool originalKinematic = false;
            Vector3 originalVelocity = Vector3.zero;
            Vector3 originalAngularVelocity = Vector3.zero;

            if (hadRigidbody)
            {
                originalKinematic = rb.isKinematic;

                // 원래 kinematic이 아닌 경우에만 조작
                if (!originalKinematic)
                {
                    originalVelocity = rb.velocity;
                    originalAngularVelocity = rb.angularVelocity;

                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
            }

            while (t < duration)
            {
                t += Time.deltaTime;
                float lerp = Mathf.Clamp01(t / duration);
                playerTr.position = Vector3.Lerp(from, targetPosition, lerp);
                yield return null;
            }

            playerTr.position = targetPosition;

            if (hadRigidbody && !originalKinematic)
            {
                rb.isKinematic = false;
                rb.velocity = originalVelocity;
                rb.angularVelocity = originalAngularVelocity;
            }

            _iswalljumping = false;
        }

        private void UpdateCurrentGroundOffset(Vector3 playerPos)
        {
            Vector3 rayStart = playerPos + Vector3.up * _groundRaycastHeight;

            if (Physics.Raycast(
                    rayStart,
                    Vector3.down,
                    out RaycastHit groundHit,
                    _groundRaycastDistance,
                    _collisionMask,
                    QueryTriggerInteraction.Ignore))
            {
                float groundY = groundHit.point.y;
                _currentGroundOffset = Mathf.Max(playerPos.y - groundY, 0.1f);
            }
        }
    }
}
