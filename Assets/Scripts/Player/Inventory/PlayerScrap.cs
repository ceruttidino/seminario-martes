using System;
using UnityEngine;

public class PlayerScrap : MonoBehaviour
{
    private const int MaxScrap = 99;

    [SerializeField] private int currentScrap = 0;

    public int CurrentScrap => currentScrap;

    public event Action<int> OnScrapChanged;

    public void RestoreForContinue(int amount)
    {
        currentScrap = Mathf.Clamp(amount, 0, MaxScrap);
        OnScrapChanged?.Invoke(currentScrap);
    }

    private void Start()
    {
        OnScrapChanged?.Invoke(currentScrap);
    }

    public void AddScrap(int amount, string source = "other")
    {
        if (amount <= 0) return;

        currentScrap = Mathf.Min(currentScrap + amount, MaxScrap);
        OnScrapChanged?.Invoke(currentScrap);
        GameMetrics.CurrencyEarned("scrap", amount, currentScrap, source);
    }

    public bool TrySpendScrap(int amount, string sink = "other")
    {
        if (amount <= 0) return false;

        if (currentScrap >= amount)
        {
            currentScrap -= amount;
            OnScrapChanged?.Invoke(currentScrap);
            GameMetrics.CurrencySpent("scrap", amount, currentScrap, sink);
            return true;
        }

        return false;
    }
}
