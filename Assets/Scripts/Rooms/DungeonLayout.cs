using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Layout dinámico: el piso crece al cruzar puertas. Cada puerta solo existe si hay una room vecina
/// real, y esa vecina siempre tiene la puerta de vuelta (mismo lado opuesto).
/// </summary>
public class DungeonLayout
{
    private readonly List<RoomInformation> allNormalRooms = new List<RoomInformation>();
    private readonly List<RoomInformation> remainingNormalRooms = new List<RoomInformation>();
    private readonly List<RoomNode> generatedRooms = new List<RoomNode>();
    private readonly Dictionary<Vector2Int, RoomNode> grid = new Dictionary<Vector2Int, RoomNode>();

    private RoomInformation shopRoomInformation;
    private RoomInformation bossRoomInformation;
    private RoomInformation buffRoomInformation;
    private List<RoomInformation> challengeRoomInformations = new List<RoomInformation>();

    private bool shopAlreadyGenerated;
    private bool bossAlreadyGenerated;
    private bool challengeAlreadyGenerated;
    private bool buffAlreadyGenerated;
    private bool preferRoomsWithSpareDoor;
    private RoomInformation forcedSelection;

    // rooms conectoras (sin enemigos)
    private readonly List<RoomInformation> connectorRooms = new List<RoomInformation>();
    private readonly List<RoomInformation> remainingConnectorRooms = new List<RoomInformation>();
    private readonly HashSet<RoomInformation> connectorSet = new HashSet<RoomInformation>();
    private int connectorTarget;       // cuántas tienen que salir en este nivel (sorteado entre mín y máx)
    private int connectorMinimum;      // las que sí o sí tienen que salir
    private int connectorsGenerated;   // las que ya salieron
    private int normalRoomsCreated;    // rooms normales creadas (incluye conectoras): sirve para repartirlas
    private int expectedNormalRooms = 1;
    private bool forceConnectorNext;

    /// <summary>Cuántas conectoras salieron hasta ahora en este nivel.</summary>
    public int ConnectorsGenerated => connectorsGenerated;
    /// <summary>Cuántas conectoras tienen que salir en este nivel.</summary>
    public int ConnectorTarget => connectorTarget;
    /// <summary>True si todavía no salió el mínimo de conectoras.</summary>
    public bool ConnectorsBelowMinimum => connectorsGenerated < connectorMinimum;

    public RoomNode StartNode { get; private set; }

    public void Build(RoomInformation startRoom, List<RoomInformation> normalRooms, RoomInformation shopRoom, RoomInformation bossRoom, List<RoomInformation> challengeRooms, RoomInformation buffRoom = null)
    {
        generatedRooms.Clear();
        grid.Clear();
        allNormalRooms.Clear();
        remainingNormalRooms.Clear();
        buffRoomInformation = buffRoom;
        buffAlreadyGenerated = false;
        preferRoomsWithSpareDoor = false;
        forcedSelection = null;

        // sin conectoras hasta que alguien llame a SetConnectorRooms (así el resto del código que usa Build no cambia)
        connectorRooms.Clear();
        remainingConnectorRooms.Clear();
        connectorSet.Clear();
        connectorTarget = 0;
        connectorMinimum = 0;
        connectorsGenerated = 0;
        normalRoomsCreated = 0;
        expectedNormalRooms = 1;
        forceConnectorNext = false;

        if (normalRooms != null)
        {
            foreach (RoomInformation room in normalRooms)
            {
                // las puertas ahora salen de room.Doors (detectadas del prefab).
                // Además se ignora cualquier room que no sea Normal, por si quedó en la lista equivocada.
                if (room == null || room.prefab == null || room.type != RoomType.Normal || room.Doors.Count == 0)
                    continue;

                // La buff room se coloca aparte, una vez por piso. No entra en el sorteo normal.
                if (buffRoom != null && room == buffRoom)
                    continue;

                allNormalRooms.Add(room);
            }
        }

        remainingNormalRooms.AddRange(allNormalRooms);

        shopRoomInformation = shopRoom;
        bossRoomInformation = bossRoom;
        challengeRoomInformations = challengeRooms != null
            ? new List<RoomInformation>(challengeRooms)
            : new List<RoomInformation>();

        shopAlreadyGenerated = false;
        bossAlreadyGenerated = false;
        challengeAlreadyGenerated = false;

        StartNode = new RoomNode("Start", startRoom);
        StartNode.gridPosition = Vector2Int.zero;

        generatedRooms.Add(StartNode);
        grid.Add(StartNode.gridPosition, StartNode);
    }

    public RoomNode CreateNextRoom(RoomNode fromNode, DoorDirection exitDirection, RoomType roomType)
    {
        return CreateNextRoom(fromNode, exitDirection, roomType, out _);
    }

    public RoomNode CreateNextRoom(RoomNode fromNode, DoorDirection exitDirection, RoomType roomType, out bool createdNew)
    {
        createdNew = false;

        if (fromNode == null || fromNode.information == null)
            return null;

        if (fromNode.HasNeighbor(exitDirection))
            return fromNode.GetNeighbor(exitDirection);

        if (IsDeadEndType(fromNode.information.type))
            return null;

        if (!fromNode.information.HasDoor(exitDirection))
            return null;

        DoorDirection requiredEntrance = GetOppositeDirection(exitDirection);
        Vector2Int newPosition = fromNode.gridPosition + DirectionToGridOffset(exitDirection);

        if (WouldPlaceSpecialNextToOpposite(newPosition, roomType))
            return null;

        if (grid.TryGetValue(newPosition, out RoomNode existing))
            return TryReuseExisting(fromNode, exitDirection, requiredEntrance, existing, roomType);

        RoomInformation selected = SelectRoom(roomType, requiredEntrance);
        if (selected == null)
            return null;

        RoomNode newNode = new RoomNode($"Room_{generatedRooms.Count}", selected);
        newNode.gridPosition = newPosition;
        grid.Add(newPosition, newNode);

        fromNode.SetNeighbor(exitDirection, newNode);
        newNode.SetNeighbor(requiredEntrance, fromNode);

        UpdateRoomDoors(fromNode);
        UpdateRoomDoors(newNode);

        generatedRooms.Add(newNode);
        MarkGenerated(roomType);
        createdNew = true;

        if (roomType == RoomType.Normal) normalRoomsCreated++;
        if (connectorSet.Contains(selected)) connectorsGenerated++;

        return newNode;
    }

    private RoomNode TryReuseExisting(RoomNode fromNode, DoorDirection exitDirection, DoorDirection requiredEntrance, RoomNode existing, RoomType roomType)
    {
        if (existing == null || existing.information == null)
            return null;

        // Si ya estaban unidas por esa puerta, se reutiliza. Nunca se "perfora" una room ya colocada
        // para inventar una puerta que el jugador no vio la primera vez.
        if (existing.GetNeighbor(requiredEntrance) == fromNode)
        {
            fromNode.SetNeighbor(exitDirection, existing);
            return existing;
        }

        if (existing.HasNeighbor(requiredEntrance))
            return null;

        if (!existing.information.HasDoor(requiredEntrance))
            return null;

        if (IsDeadEndType(existing.information.type) && existing.GetNeighborsCount() >= 1)
            return null;

        if (AreIncompatibleSpecialRooms(fromNode.information.type, existing.information.type))
            return null;

        if (roomType != RoomType.Normal && existing.information.type != roomType)
            return null;

        fromNode.SetNeighbor(exitDirection, existing);
        existing.SetNeighbor(requiredEntrance, fromNode);
        UpdateRoomDoors(fromNode);
        UpdateRoomDoors(existing);
        return existing;
    }

    private RoomInformation SelectRoom(RoomType roomType, DoorDirection requiredEntrance)
    {
        if (roomType == RoomType.Normal)
        {
            if (forcedSelection != null)
            {
                RoomInformation forced = forcedSelection;
                forcedSelection = null;
                return forced.prefab != null && forced.HasDoor(requiredEntrance) ? forced : null;
            }

            // el DungeonManager pidió una conectora sí o sí (para llegar al mínimo)
            if (forceConnectorNext)
                return PickConnectorWithDoor(requiredEntrance);

            // a veces, en lugar de una room normal sale una conectora
            if (ShouldPlaceConnector())
            {
                RoomInformation connector = PickConnectorWithDoor(requiredEntrance);
                if (connector != null)
                    return connector;
            }

            return PickNormalWithDoor(requiredEntrance);
        }

        if (roomType == RoomType.Shop)
        {
            if (shopAlreadyGenerated || shopRoomInformation == null || shopRoomInformation.prefab == null)
                return null;

            return shopRoomInformation.HasDoor(requiredEntrance) ? shopRoomInformation : null;
        }

        if (roomType == RoomType.Boss)
        {
            if (bossAlreadyGenerated || bossRoomInformation == null || bossRoomInformation.prefab == null)
                return null;

            return bossRoomInformation.HasDoor(requiredEntrance) ? bossRoomInformation : null;
        }

        if (roomType == RoomType.Challenge)
        {
            if (challengeAlreadyGenerated || challengeRoomInformations == null || challengeRoomInformations.Count == 0)
                return null;

            List<RoomInformation> validChallenges = new List<RoomInformation>();
            foreach (RoomInformation challengeRoom in challengeRoomInformations)
            {
                if (challengeRoom == null || challengeRoom.prefab == null)
                    continue;

                if (!string.IsNullOrEmpty(challengeRoom.challengeId) && ChallengeRunState.WasCompleted(challengeRoom.challengeId))
                    continue;

                if (challengeRoom.HasDoor(requiredEntrance))
                    validChallenges.Add(challengeRoom);
            }

            if (validChallenges.Count == 0)
                return null;

            return validChallenges[Random.Range(0, validChallenges.Count)];
        }

        return null;
    }

    private RoomInformation PickNormalWithDoor(DoorDirection requiredEntrance)
    {
        RoomInformation selected = PickFromPool(remainingNormalRooms, requiredEntrance);
        if (selected != null)
            return selected;

        // Pisos largos: si se acabó el pool, se reusa (sin inventar prefabs que no tengan esa puerta).
        remainingNormalRooms.Clear();
        remainingNormalRooms.AddRange(allNormalRooms);
        return PickFromPool(remainingNormalRooms, requiredEntrance);
    }

    // ---------------- ROOMS CONECTORAS ----------------

    /// <summary>
    /// Se llama justo después de Build. 'target' = cuántas conectoras salen en este nivel (ya sorteado),
    /// 'minimum' = las que sí o sí tienen que salir, 'expectedNormals' = largo aproximado del nivel.
    /// </summary>
    public void SetConnectorRooms(List<RoomInformation> connectors, int target, int minimum, int expectedNormals)
    {
        connectorRooms.Clear();
        remainingConnectorRooms.Clear();
        connectorSet.Clear();

        if (connectors != null)
        {
            foreach (RoomInformation room in connectors)
            {
                if (room == null || room.prefab == null || room.type != RoomType.Normal || room.Doors.Count == 0)
                    continue;

                if (room == buffRoomInformation || connectorSet.Contains(room))
                    continue;

                connectorRooms.Add(room);
                connectorSet.Add(room);
            }
        }

        // Una conectora nunca entra en el sorteo de rooms normales (por si quedó en las dos listas)
        allNormalRooms.RemoveAll(connectorSet.Contains);
        remainingNormalRooms.RemoveAll(connectorSet.Contains);
        remainingConnectorRooms.AddRange(connectorRooms);

        connectorTarget = connectorRooms.Count > 0 ? Mathf.Max(0, target) : 0;
        connectorMinimum = Mathf.Clamp(minimum, 0, connectorTarget);
        expectedNormalRooms = Mathf.Max(1, expectedNormals);
    }

    /// <summary>Crea una conectora detrás de esa puerta (la usa el DungeonManager para llegar al mínimo).</summary>
    public RoomNode CreateConnectorRoom(RoomNode fromNode, DoorDirection exitDirection, out bool createdNew)
    {
        createdNew = false;

        if (connectorsGenerated >= connectorTarget || connectorRooms.Count == 0)
            return null;

        forceConnectorNext = true;
        RoomNode node = CreateNextRoom(fromNode, exitDirection, RoomType.Normal, out createdNew);
        forceConnectorNext = false;

        return node;
    }

    /// <summary>
    /// Reparte las conectoras a lo largo del nivel: la chance es "conectoras que faltan / rooms normales que faltan".
    /// Ej: faltan 2 conectoras y quedan ~8 rooms normales = 25% en cada room nueva.
    /// </summary>
    private bool ShouldPlaceConnector()
    {
        int remaining = connectorTarget - connectorsGenerated;
        if (remaining <= 0 || connectorRooms.Count == 0)
            return false;

        int slotsLeft = Mathf.Max(1, expectedNormalRooms - normalRoomsCreated);
        return Random.value < (float)remaining / slotsLeft;
    }

    private RoomInformation PickConnectorWithDoor(DoorDirection requiredEntrance)
    {
        if (connectorsGenerated >= connectorTarget)
            return null;

        RoomInformation selected = PickFromPool(remainingConnectorRooms, requiredEntrance);
        if (selected != null)
            return selected;

        // Si ya salieron todas las conectoras distintas, se pueden repetir
        remainingConnectorRooms.Clear();
        remainingConnectorRooms.AddRange(connectorRooms);
        return PickFromPool(remainingConnectorRooms, requiredEntrance);
    }

    // ---------------------------------------------------------

    public void SetPreferSpareDoors(bool prefer)
    {
        preferRoomsWithSpareDoor = prefer;
    }

    public RoomNode CreateBuffRoom(RoomNode fromNode, DoorDirection exitDirection, out bool createdNew)
    {
        createdNew = false;

        if (buffAlreadyGenerated || buffRoomInformation == null || buffRoomInformation.prefab == null)
            return null;

        forcedSelection = buffRoomInformation;
        RoomNode node = CreateNextRoom(fromNode, exitDirection, RoomType.Normal, out createdNew);
        forcedSelection = null;

        if (createdNew)
            buffAlreadyGenerated = true;

        return node;
    }

    private RoomInformation PickFromPool(List<RoomInformation> pool, DoorDirection requiredEntrance)
    {
        List<RoomInformation> valid = new List<RoomInformation>();
        foreach (RoomInformation room in pool)
        {
            if (room != null && room.prefab != null && room.HasDoor(requiredEntrance))
                valid.Add(room);
        }

        if (valid.Count == 0)
            return null;

        // Mientras falten shop / boss / challenge / buff, se prefieren prefabs con una puerta de sobra
        // para poder colgar esas rooms sin inventar puertas.
        if (preferRoomsWithSpareDoor)
        {
            List<RoomInformation> spacious = valid.FindAll(room => room.Doors.Count >= 2);
            if (spacious.Count > 0)
                valid = spacious;
        }

        RoomInformation selected = valid[Random.Range(0, valid.Count)];
        pool.Remove(selected);
        return selected;
    }

    private void MarkGenerated(RoomType roomType)
    {
        if (roomType == RoomType.Shop)
            shopAlreadyGenerated = true;
        else if (roomType == RoomType.Boss)
            bossAlreadyGenerated = true;
        else if (roomType == RoomType.Challenge)
            challengeAlreadyGenerated = true;
    }

    private static bool IsDeadEndType(RoomType type)
    {
        return type == RoomType.Shop || type == RoomType.Boss || type == RoomType.Challenge;
    }

    private static bool AreIncompatibleSpecialRooms(RoomType a, RoomType b)
    {
        return IsDeadEndType(a) && IsDeadEndType(b);
    }

    private bool WouldPlaceSpecialNextToOpposite(Vector2Int position, RoomType newRoomType)
    {
        if (!IsDeadEndType(newRoomType))
            return false;

        foreach (DoorDirection dir in System.Enum.GetValues(typeof(DoorDirection)))
        {
            if (!grid.TryGetValue(position + DirectionToGridOffset(dir), out RoomNode neighbor))
                continue;

            if (neighbor == null || neighbor.information == null)
                continue;

            if (AreIncompatibleSpecialRooms(newRoomType, neighbor.information.type))
                return true;
        }

        return false;
    }

    private static Vector2Int DirectionToGridOffset(DoorDirection dir)
    {
        switch (dir)
        {
            case DoorDirection.Up: return Vector2Int.up;
            case DoorDirection.Down: return Vector2Int.down;
            case DoorDirection.Right: return Vector2Int.right;
            case DoorDirection.Left: return Vector2Int.left;
            default: return Vector2Int.zero;
        }
    }

    public static DoorDirection GetOppositeDirection(DoorDirection direction)
    {
        return direction.Opposite();
    }

    private static void UpdateRoomDoors(RoomNode node)
    {
        if (node != null && node.spawnedInstance != null)
            node.spawnedInstance.ConfigureDoors(node);
    }

    public List<RoomNode> GetAllRooms()
    {
        return generatedRooms;
    }

    /// <summary>
    /// NUEVO: true si la room tiene al menos una puerta del prefab sin usar que da a un lugar VACÍO del mapa.
    /// Es lo que hace falta para que el nivel pueda seguir creciendo desde esa room.
    /// </summary>
    public bool HasFreeDoorSpot(RoomNode node)
    {
        if (node == null || node.information == null)
            return false;

        foreach (DoorDirection dir in node.information.Doors)
        {
            if (node.HasNeighbor(dir))
                continue;

            if (!grid.ContainsKey(node.gridPosition + DirectionToGridOffset(dir)))
                return true;
        }

        return false;
    }

    public DungeonLayoutSaveData CaptureState()
    {
        DungeonLayoutSaveData state = new DungeonLayoutSaveData
        {
            shopAlreadyGenerated = shopAlreadyGenerated,
            bossAlreadyGenerated = bossAlreadyGenerated,
            challengeAlreadyGenerated = challengeAlreadyGenerated,
            buffAlreadyGenerated = buffAlreadyGenerated,
            preferRoomsWithSpareDoors = preferRoomsWithSpareDoor,
            connectorTarget = connectorTarget,
            connectorMinimum = connectorMinimum,
            connectorsGenerated = connectorsGenerated,
            normalRoomsCreated = normalRoomsCreated,
            expectedNormalRooms = expectedNormalRooms
        };

        foreach (RoomInformation room in remainingNormalRooms)
            if (room != null) state.remainingNormalRoomIDs.Add(room.SaveID);

        foreach (RoomInformation room in remainingConnectorRooms)
            if (room != null) state.remainingConnectorRoomIDs.Add(room.SaveID);

        foreach (RoomNode node in generatedRooms)
        {
            SavedRoomNode savedNode = new SavedRoomNode
            {
                nodeID = node.uniqueNodeID,
                roomID = node.information != null ? node.information.SaveID : string.Empty,
                gridX = node.gridPosition.x,
                gridY = node.gridPosition.y,
                hasBeenVisited = node.hasBeenVisited,
                isShopUnlocked = node.isShopUnlocked,
                isSealed = node.isSealed
            };

            foreach (KeyValuePair<DoorDirection, RoomNode> link in node.neighboors)
            {
                if (link.Value == null) continue;
                savedNode.links.Add(new SavedRoomLink
                {
                    direction = (int)link.Key,
                    targetNodeID = link.Value.uniqueNodeID
                });
            }

            state.rooms.Add(savedNode);
        }

        return state;
    }

    public bool RestoreState(DungeonLayoutSaveData state, System.Func<string, RoomInformation> resolveRoom)
    {
        if (state == null || state.rooms == null || resolveRoom == null)
            return false;

        generatedRooms.Clear();
        grid.Clear();
        Dictionary<string, RoomNode> nodesByID = new Dictionary<string, RoomNode>();

        foreach (SavedRoomNode savedNode in state.rooms)
        {
            if (savedNode == null || string.IsNullOrEmpty(savedNode.nodeID) || nodesByID.ContainsKey(savedNode.nodeID))
                return false;

            RoomInformation information = resolveRoom(savedNode.roomID);
            if (information == null || information.prefab == null)
            {
                Debug.LogError($"[DungeonLayout] No se pudo resolver la room guardada '{savedNode.roomID}'.");
                return false;
            }

            RoomNode node = new RoomNode(savedNode.nodeID, information)
            {
                gridPosition = new Vector2Int(savedNode.gridX, savedNode.gridY),
                hasBeenVisited = savedNode.hasBeenVisited,
                isShopUnlocked = savedNode.isShopUnlocked,
                isSealed = savedNode.isSealed
            };

            nodesByID.Add(node.uniqueNodeID, node);
            generatedRooms.Add(node);
            grid.Add(node.gridPosition, node);
        }

        foreach (SavedRoomNode savedNode in state.rooms)
        {
            RoomNode node = nodesByID[savedNode.nodeID];
            foreach (SavedRoomLink link in savedNode.links)
            {
                if (link == null || !System.Enum.IsDefined(typeof(DoorDirection), link.direction))
                    return false;
                if (!nodesByID.TryGetValue(link.targetNodeID, out RoomNode target))
                    return false;

                node.SetNeighbor((DoorDirection)link.direction, target);
            }
        }

        if (!nodesByID.TryGetValue("Start", out RoomNode startNode))
            return false;
        StartNode = startNode;

        remainingNormalRooms.Clear();
        foreach (string roomID in state.remainingNormalRoomIDs)
        {
            RoomInformation room = resolveRoom(roomID);
            if (room == null) return false;
            remainingNormalRooms.Add(room);
        }

        remainingConnectorRooms.Clear();
        foreach (string roomID in state.remainingConnectorRoomIDs)
        {
            RoomInformation room = resolveRoom(roomID);
            if (room == null) return false;
            remainingConnectorRooms.Add(room);
        }

        shopAlreadyGenerated = state.shopAlreadyGenerated;
        bossAlreadyGenerated = state.bossAlreadyGenerated;
        challengeAlreadyGenerated = state.challengeAlreadyGenerated;
        buffAlreadyGenerated = state.buffAlreadyGenerated;
        preferRoomsWithSpareDoor = state.preferRoomsWithSpareDoors;
        connectorTarget = state.connectorTarget;
        connectorMinimum = state.connectorMinimum;
        connectorsGenerated = state.connectorsGenerated;
        normalRoomsCreated = state.normalRoomsCreated;
        expectedNormalRooms = Mathf.Max(1, state.expectedNormalRooms);
        forceConnectorNext = false;
        forcedSelection = null;
        return true;
    }
}