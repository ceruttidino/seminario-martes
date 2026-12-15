using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
public sealed class RunSaveData
{
    public int version = RunSaveSystem.SaveVersion;
    public int currentFloor;
    public string currentNodeID;
    public bool hasEntryDirection;
    public int entryDirection;
    public string selectedBossRoomID;
    public bool challengeSpawned;
    public bool buffRoomSpawned;
    public bool restartCurrentRoomEncounter;
    public int health;
    public int maxHealth;
    public int scrap;
    public int keys;
    public bool poisoned;
    public int poisonRoomsSinceTick;
    public List<string> usedBossIDs = new List<string>();
    public List<string> completedChallenges = new List<string>();
    public List<string> collectedUpgradeIDs = new List<string>();
    public DungeonProgressionSaveData progression = new DungeonProgressionSaveData();
    public DungeonLayoutSaveData layout = new DungeonLayoutSaveData();
}

[Serializable]
public sealed class DungeonProgressionSaveData
{
    public int currentNormalRoomsCount;
    public bool shopSpawned;
    public bool bossSpawned;
    public int roomsBeforeShop;
    public int roomsBeforeBoss;
    public int extraRoomsAfterBoss;
    public int normalRoomsAfterBoss;
}

[Serializable]
public sealed class DungeonLayoutSaveData
{
    public List<SavedRoomNode> rooms = new List<SavedRoomNode>();
    public List<string> remainingNormalRoomIDs = new List<string>();
    public List<string> remainingConnectorRoomIDs = new List<string>();
    public bool shopAlreadyGenerated;
    public bool bossAlreadyGenerated;
    public bool challengeAlreadyGenerated;
    public bool buffAlreadyGenerated;
    public bool preferRoomsWithSpareDoors;
    public int connectorTarget;
    public int connectorMinimum;
    public int connectorsGenerated;
    public int normalRoomsCreated;
    public int expectedNormalRooms;
}

[Serializable]
public sealed class SavedRoomNode
{
    public string nodeID;
    public string roomID;
    public int gridX;
    public int gridY;
    public bool hasBeenVisited;
    public bool isShopUnlocked;
    public bool isSealed;
    public List<SavedRoomLink> links = new List<SavedRoomLink>();
}

[Serializable]
public sealed class SavedRoomLink
{
    public int direction;
    public string targetNodeID;
}

public static class RunSaveSystem
{
    public const int SaveVersion = 1;
    private const string SaveFileName = "run-save.json";

    private static RunSaveData pendingContinue;
    private static bool savingDisabled;

    private static string SavePath => Path.Combine(Application.persistentDataPath, SaveFileName);
    public static bool HasSave => TryRead(out _);

    public static bool RequestContinue()
    {
        if (!TryRead(out RunSaveData save))
            return false;

        pendingContinue = save;
        savingDisabled = false;
        return true;
    }

    public static RunSaveData ConsumePendingContinue()
    {
        RunSaveData save = pendingContinue;
        pendingContinue = null;
        return save;
    }

    public static void EnableSaving()
    {
        savingDisabled = false;
    }

    public static bool Save(RunSaveData save)
    {
        if (savingDisabled)
            return false;

        if (save == null)
        {
            Debug.LogError("[RunSaveSystem] No se puede guardar una partida vacía.");
            return false;
        }

        string temporaryPath = SavePath + ".tmp";
        try
        {
            save.version = SaveVersion;
            string json = JsonUtility.ToJson(save);
            File.WriteAllText(temporaryPath, json);

            if (File.Exists(SavePath))
                File.Replace(temporaryPath, SavePath, null);
            else
                File.Move(temporaryPath, SavePath);

            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"[RunSaveSystem] No se pudo guardar la partida en '{SavePath}': {exception}");
            return false;
        }
    }

    public static void Clear()
    {
        savingDisabled = true;
        try
        {
            if (File.Exists(SavePath))
                File.Delete(SavePath);

            string temporaryPath = SavePath + ".tmp";
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);

            pendingContinue = null;
        }
        catch (Exception exception)
        {
            Debug.LogError($"[RunSaveSystem] No se pudo borrar el guardado: {exception}");
        }
    }

    private static bool TryRead(out RunSaveData save)
    {
        save = null;
        if (!File.Exists(SavePath))
            return false;

        try
        {
            save = JsonUtility.FromJson<RunSaveData>(File.ReadAllText(SavePath));
            if (save == null || save.version != SaveVersion || save.layout == null ||
                save.layout.rooms == null || save.progression == null ||
                string.IsNullOrEmpty(save.currentNodeID))
            {
                Debug.LogWarning($"[RunSaveSystem] El guardado '{SavePath}' no es válido o pertenece a otra versión.");
                save = null;
                return false;
            }

            save.usedBossIDs = save.usedBossIDs ?? new List<string>();
            save.completedChallenges = save.completedChallenges ?? new List<string>();
            save.collectedUpgradeIDs = save.collectedUpgradeIDs ?? new List<string>();
            save.layout.remainingNormalRoomIDs = save.layout.remainingNormalRoomIDs ?? new List<string>();
            save.layout.remainingConnectorRoomIDs = save.layout.remainingConnectorRoomIDs ?? new List<string>();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"[RunSaveSystem] No se pudo leer el guardado en '{SavePath}': {exception}");
            save = null;
            return false;
        }
    }
}
