using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Collider2D))]
public class RoomDoor : MonoBehaviour
{
    private const int BossFrameWidth = 138;
    private const int BossFrameHeight = 92;
    private const float BossPixelsPerUnit = 128f;

    [SerializeField] private DoorDirection direction;
    [SerializeField] private bool isLocked;
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Header("Debugging")]
    [SerializeField] public RoomType currentDoorType;

    [Header("Door Sprites")]
    [SerializeField] private Sprite normalDoorSprite;
    [SerializeField] private Sprite shopDoorSprite;
    [SerializeField] private Sprite buffDoorSprite;
    [SerializeField] private Sprite bossDoorSprite;

    [Header("Shop Locked Door (Candado)")]
    [SerializeField] private Sprite lockedDoorSprite;
    [SerializeField] private Sprite[] unlockAnimationFrames;
    [SerializeField] private float unlockFrameRate = 14f;

    [Header("Combat Door")]
    [SerializeField] private Sprite combatClosedSprite;
    [SerializeField] private Sprite combatOpenSprite;
    [SerializeField] private Sprite[] combatAnimationFrames;
    [SerializeField] private float combatFrameRate = 14f;

    [Header("Boss Door")]
    [Tooltip("Tira PUERTAV2jefe anim. Frame 0 = cerrada, ultimo = abierta con calavera.")]
    [SerializeField] private Sprite[] bossAnimationFrames;
    [SerializeField] private Texture2D bossAnimSheet;
    [SerializeField] private float bossFrameRate = 16f;

    private Sprite[] runtimeBossFrames;

    private RoomNode myNode;

    private bool canTrigger = true;
    private bool isAnimating = false;
    private Coroutine doorAnimRoutine;

    private const float LockpickRange = 1.35f;
    // Distancia (hacia el interior de la room) a la que flota el cartel "F" de la puerta con candado.
    private const float UnlockPromptDistance = 0.85f;

    private InteractPrompt unlockPrompt;
    private bool playerInRange = false;
    private GameObject currentPlayer;
    private GameObject cachedPlayer;
    private Collider2D doorCollider;
    private bool pendingUnlock;
    private Action pendingUnlockComplete;

    public DoorDirection Direction => direction;
    public bool IsLocked => isLocked;
    public bool IsAnimating => isAnimating;
    public bool UsesBranchUnlockSfx => currentDoorType != RoomType.Shop && currentDoorType != RoomType.Boss;

    private bool BelongsToBossRoom()
    {
        RoomInstance room = GetComponentInParent<RoomInstance>();
        return room != null && room.IsBossRoom;
    }

    private bool IsShopDoor => currentDoorType == RoomType.Shop;
    private bool IsBossDoor => currentDoorType == RoomType.Boss;
    private bool leadsToBuffRoom;

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        EnsureBossFrames();
    }

    private void Update()
    {
        if (GamePause.IsGameplayFrozen)
        {
            SetUnlockPromptVisible(false);
            return;
        }

        bool shopCanUnlock = isLocked && !isAnimating && IsShopDoor;
        bool nearForPrompt = shopCanUnlock && TryGetNearbyPlayer(out _) && !RoomBlocksLockpick();
        SetUnlockPromptVisible(nearForPrompt);

        if (Keyboard.current == null || !Keyboard.current.fKey.wasPressedThisFrame)
            return;

        if (!TryGetNearbyPlayer(out GameObject player))
            return;

        // Con enemigos vivos, F en la puerta no abre nada. Si el cuerpo quedó metido en el marco, lo suelta.
        if (RoomBlocksLockpick())
        {
            player.GetComponent<PlayerMovement>()?.ReleaseFromSolids();
            return;
        }

        if (!shopCanUnlock)
            return;

        TryUnlock(player);
    }

    /// <summary>Hacia donde queda el interior de la room respecto de esta puerta (la puerta esta en la pared).</summary>
    private Vector3 InwardDirection()
    {
        switch (direction)
        {
            case DoorDirection.Up: return Vector3.down;
            case DoorDirection.Down: return Vector3.up;
            case DoorDirection.Left: return Vector3.right;
            default: return Vector3.left;
        }
    }

    private void SetUnlockPromptVisible(bool visible)
    {
        if (visible)
        {
            // Se crea recien cuando hace falta: la mayoria de las puertas nunca lo necesita.
            // Si el cartel falla, la ganzua con F sigue funcionando igual.
            if (unlockPrompt == null)
            {
                try
                {
                    unlockPrompt = InteractPrompt.Create(transform, InwardDirection() * UnlockPromptDistance);
                }
                catch (System.Exception exception)
                {
                    Debug.LogException(exception, this);
                }
            }
            else
            {
                unlockPrompt.SetWorldOffset(InwardDirection() * UnlockPromptDistance);
            }
        }

        if (unlockPrompt != null)
            unlockPrompt.SetVisible(visible);
    }

    private bool TryGetNearbyPlayer(out GameObject player)
    {
        player = null;

        if (cachedPlayer == null)
        {
            cachedPlayer = GameObject.FindGameObjectWithTag("Player");
        }

        if (cachedPlayer == null) return false;

        if (doorCollider == null)
            doorCollider = GetComponent<Collider2D>();

        // Distancia al borde de la puerta, sin Physics2D.Distance: esa llamada (entre el trigger
        // de la puerta y el collider del jugador) puede colgar el editor al apretar F.
        Vector2 playerPosition = cachedPlayer.transform.position;
        Vector2 doorPoint = doorCollider != null
            ? (Vector2)doorCollider.bounds.ClosestPoint(playerPosition)
            : (Vector2)transform.position;

        if (Vector2.Distance(doorPoint, playerPosition) > LockpickRange)
            return false;

        player = cachedPlayer;
        return true;
    }

    private void OnDisable()
    {
        isAnimating = false;
        doorAnimRoutine = null;
        pendingUnlock = false;
        pendingUnlockComplete = null;

        if (unlockPrompt != null)
            unlockPrompt.SetVisible(false);
    }

    public void Initialize(RoomNode node, DoorDirection newDirection)
    {
        myNode = node;
        direction = newDirection;
        canTrigger = true;
        RotateDoorVisuals(direction);
        EnsureBossFrames();
    }

    private void RotateDoorVisuals(DoorDirection dir)
    {
        switch (dir)
        {
            case DoorDirection.Up:
                transform.rotation = Quaternion.Euler(0, 0, 0);
                break;
            case DoorDirection.Right:
                transform.rotation = Quaternion.Euler(0, 0, -90);
                break;
            case DoorDirection.Down:
                transform.rotation = Quaternion.Euler(0, 0, 180);
                break;
            case DoorDirection.Left:
                transform.rotation = Quaternion.Euler(0, 0, 90);
                break;
        }
    }

    public void SetLocked(bool locked)
    {
        CancelDoorAnimation();
        pendingUnlock = false;
        pendingUnlockComplete = null;
        isLocked = locked;
        UpdateDoorVisual();
    }

    public void SetDoorType(RoomType type, RoomNode node)
    {
        if (BelongsToBossRoom())
            type = RoomType.Boss;

        if (currentDoorType == RoomType.Shop && type == RoomType.Normal) return;
        if (currentDoorType == RoomType.Boss && type == RoomType.Normal) return;

        if (spriteRenderer == null) return;

        spriteRenderer.color = Color.white;
        myNode = node;
        currentDoorType = type;
        leadsToBuffRoom = node != null && node.information != null && node.information.IsBuffRoom;

        if (type == RoomType.Shop)
        {
            isLocked = !node.isShopUnlocked;
        }

        CancelDoorAnimation();
        UpdateDoorVisual();
    }

    private Sprite[] GetBossFrames()
    {
        EnsureBossFrames();

        if (HasSerializedBossFrames())
            return bossAnimationFrames;

        return runtimeBossFrames;
    }

    private bool HasSerializedBossFrames()
    {
        return bossAnimationFrames != null
            && bossAnimationFrames.Length > 1
            && bossAnimationFrames[0] != null
            && bossAnimationFrames[bossAnimationFrames.Length - 1] != null;
    }

    private void EnsureBossFrames()
    {
        if (HasSerializedBossFrames())
            return;

        if (runtimeBossFrames != null && runtimeBossFrames.Length > 0)
            return;

        if (bossAnimSheet == null) return;

        int count = Mathf.Max(1, bossAnimSheet.width / BossFrameWidth);
        runtimeBossFrames = new Sprite[count];

        for (int i = 0; i < count; i++)
        {
            runtimeBossFrames[i] = Sprite.Create(
                bossAnimSheet,
                new Rect(i * BossFrameWidth, 0f, BossFrameWidth, BossFrameHeight),
                new Vector2(0.5f, 0.5f),
                BossPixelsPerUnit,
                0,
                SpriteMeshType.FullRect);
        }
    }

    private Sprite GetBossClosedSprite()
    {
        Sprite[] frames = GetBossFrames();
        if (frames != null && frames.Length > 0 && frames[0] != null)
            return frames[0];

        return bossDoorSprite != null ? bossDoorSprite : (BelongsToBossRoom() ? null : combatClosedSprite);
    }

    private Sprite GetBossOpenSprite()
    {
        Sprite[] frames = GetBossFrames();
        if (frames != null && frames.Length > 0)
        {
            Sprite last = frames[frames.Length - 1];
            if (last != null) return last;
        }

        return bossDoorSprite != null ? bossDoorSprite : (BelongsToBossRoom() ? spriteRenderer.sprite : combatOpenSprite);
    }

    private void UpdateDoorVisual()
    {
        if (spriteRenderer == null) return;

        if (BelongsToBossRoom())
            currentDoorType = RoomType.Boss;

        if (isLocked)
        {
            if (IsShopDoor)
            {
                if (lockedDoorSprite != null) spriteRenderer.sprite = lockedDoorSprite;
            }
            else if (IsBossDoor)
            {
                Sprite closed = GetBossClosedSprite();
                if (closed != null) spriteRenderer.sprite = closed;
            }
            else if (combatClosedSprite != null)
            {
                spriteRenderer.sprite = combatClosedSprite;
            }
            return;
        }

        if (IsShopDoor)
        {
            if (shopDoorSprite != null) spriteRenderer.sprite = shopDoorSprite;
            return;
        }

        if (IsBossDoor)
        {
            Sprite open = GetBossOpenSprite();
            if (open != null) spriteRenderer.sprite = open;
            return;
        }

        if (leadsToBuffRoom && buffDoorSprite != null)
        {
            spriteRenderer.sprite = buffDoorSprite;
            return;
        }

        if (combatOpenSprite != null)
        {
            spriteRenderer.sprite = combatOpenSprite;
            return;
        }

        if (normalDoorSprite != null) spriteRenderer.sprite = normalDoorSprite;
    }

    public void PlayUnlockAnimation(Action onComplete = null)
    {
        if (isLocked && isAnimating)
        {
            pendingUnlock = true;
            pendingUnlockComplete = onComplete;
            return;
        }

        CancelDoorAnimation();
        pendingUnlock = false;
        pendingUnlockComplete = null;

        if (!isLocked)
        {
            UpdateDoorVisual();
            onComplete?.Invoke();
            return;
        }

        isLocked = false;

        if (!gameObject.activeInHierarchy)
        {
            UpdateDoorVisual();
            onComplete?.Invoke();
            return;
        }

        isAnimating = true;
        doorAnimRoutine = StartCoroutine(UnlockAnimationRoutine(onComplete));
    }

    private IEnumerator UnlockAnimationRoutine(Action onComplete)
    {
        if (IsShopDoor)
        {
            yield return PlaySpriteFrames(unlockAnimationFrames, unlockFrameRate, reverse: false);
        }
        else if (IsBossDoor)
        {
            yield return PlaySpriteFrames(GetBossFrames(), bossFrameRate, reverse: false);
        }
        else
        {
            yield return PlaySpriteFrames(combatAnimationFrames, combatFrameRate, reverse: false);
        }

        isAnimating = false;
        doorAnimRoutine = null;
        UpdateDoorVisual();
        onComplete?.Invoke();
    }

    public float GetLockAnimationDuration()
    {
        if (IsShopDoor)
            return 0f;

        Sprite[] frames = IsBossDoor ? GetBossFrames() : combatAnimationFrames;
        float rate = IsBossDoor ? bossFrameRate : combatFrameRate;
        if (frames == null || frames.Length == 0)
            return 0.35f;

        return frames.Length / Mathf.Max(1f, rate);
    }

    public void PlayLockAnimation()
    {
        if (pendingUnlock)
            return;

        if (IsShopDoor)
        {
            SetLocked(true);
            return;
        }

        if (isLocked && !isAnimating)
        {
            UpdateDoorVisual();
            return;
        }

        if (isLocked && isAnimating)
            return;

        CancelDoorAnimation();
        isLocked = true;

        if (!gameObject.activeInHierarchy)
        {
            UpdateDoorVisual();
            return;
        }

        isAnimating = true;
        doorAnimRoutine = StartCoroutine(LockAnimationRoutine());
    }

    private IEnumerator LockAnimationRoutine()
    {
        if (IsBossDoor)
            yield return PlaySpriteFrames(GetBossFrames(), bossFrameRate, reverse: true);
        else
            yield return PlaySpriteFrames(combatAnimationFrames, combatFrameRate, reverse: true);

        isAnimating = false;
        doorAnimRoutine = null;
        UpdateDoorVisual();

        if (pendingUnlock)
        {
            pendingUnlock = false;
            Action complete = pendingUnlockComplete;
            pendingUnlockComplete = null;
            PlayUnlockAnimation(complete);
        }
    }

    private IEnumerator PlaySpriteFrames(Sprite[] frames, float frameRate, bool reverse)
    {
        if (frames == null || frames.Length == 0 || spriteRenderer == null)
            yield break;

        float frameDuration = 1f / Mathf.Max(1f, frameRate);

        if (reverse)
        {
            for (int i = frames.Length - 1; i >= 0; i--)
            {
                if (frames[i] != null) spriteRenderer.sprite = frames[i];
                yield return new WaitForSeconds(frameDuration);
            }
        }
        else
        {
            for (int i = 0; i < frames.Length; i++)
            {
                if (frames[i] != null) spriteRenderer.sprite = frames[i];
                yield return new WaitForSeconds(frameDuration);
            }
        }
    }

    private void CancelDoorAnimation()
    {
        if (doorAnimRoutine != null)
        {
            StopCoroutine(doorAnimRoutine);
            doorAnimRoutine = null;
        }
        isAnimating = false;
    }

    public void RefreshFromNeighbor(RoomNode neighbor)
    {
        if (neighbor == null) return;

        SetDoorType(neighbor.information.type, neighbor);
    }

    private void TryUnlock(GameObject player)
    {
        if (player == null) return;
        if (RoomBlocksLockpick()) return;

        PlayerKeys keys = player.GetComponent<PlayerKeys>();
        if (keys == null)
            keys = player.GetComponentInParent<PlayerKeys>();

        if (keys == null || !keys.UseKey())
        {
            GameMetrics.LockpickFailed("shop_door");
            return;
        }

        GameMetrics.LockpickUsed("shop_door");

        if (myNode != null)
            myNode.isShopUnlocked = true;

        AudioManager.PlaySfx(GameSfx.ShopLockpick);

        PlayUnlockAnimation(() =>
        {
            if (playerInRange && canTrigger)
            {
                canTrigger = false;
                DungeonManager.Instance.TryMoveToNextRoom(direction);
            }
        });
    }

    private bool RoomBlocksLockpick()
    {
        RoomInstance room = GetComponentInParent<RoomInstance>();
        if (room == null && DungeonManager.Instance != null)
            room = DungeonManager.Instance.CurrentRoom;

        if (room == null)
            return false;

        if (room.IsInCombat)
            return true;

        ChallengeRoomController challenge = room.GetComponent<ChallengeRoomController>();
        return challenge != null && challenge.HoldsDoorsLocked;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!other.CompareTag("Player")) return;

        playerInRange = true;
        currentPlayer = other.attachedRigidbody != null ? other.attachedRigidbody.gameObject : other.gameObject;

        if (GamePause.IsGameplayFrozen) return;

        if (RoomBlocksLockpick() || !canTrigger || isLocked)
        {
            return;
        }

        canTrigger = false;
        DungeonManager.Instance.TryMoveToNextRoom(direction);
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        if (!other.CompareTag("Player")) return;

        playerInRange = false;
        currentPlayer = null;
        canTrigger = true;
    }
}
