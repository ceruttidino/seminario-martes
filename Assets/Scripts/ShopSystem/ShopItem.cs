using UnityEngine;

public class ShopItem : MonoBehaviour
{
    private ShopItemData data;
    private bool purchased;

    public void Setup(ShopItemData itemData)
    {
        data = itemData;
    }

    public void TryBuy(PlayerScrap scrap, GameObject player)
    {
        if (purchased) return;

        if (!scrap.TrySpendScrap(data.price))
            return;

        purchased = true;

        ApplyEffect(player);

        Destroy(gameObject);
    }

    private void ApplyEffect(GameObject player)
    {
        if (data.effect == null) return;

        switch (data.effect.lootType)
        {
            case LootType.Scrap:
                player.GetComponent<PlayerScrap>()
                    ?.AddScrap(data.effect.scrapAmount, "shop");
                break;

            case LootType.Health:
                player.GetComponent<PlayerHealth>()
                    ?.PlayerHeal(data.effect.healthAmount);
                break;

            case LootType.Key:
                player.GetComponent<PlayerKeys>()
                    ?.AddKeys(data.effect.keyAmount, "shop");
                break;

            case LootType.Upgrade:
                player.GetComponent<PlayerUpgradeManager>()
                    ?.CollectUpgrade(data.effect.upgradeSO, "shop");
                break;
        }
    }

    public bool TryInspect(out Sprite icon, out string title, out string body)
    {
        icon = null;
        title = null;
        body = null;
        if (purchased || data == null || data.effect == null)
            return false;

        LootItem effect = data.effect;
        if (effect.lootType == LootType.Upgrade && effect.upgradeSO != null)
        {
            UpgradeSO real = effect.upgradeSO.Canonical;
            icon = real.icon != null ? real.icon : effect.icon;
            title = TabMenuUI.EnglishItemName(real.upgradeName);
            body = (string.IsNullOrWhiteSpace(real.description) ? "Mejora." : real.description.Trim().Trim('\''))
                + "\nPrecio: " + data.price + " scrap.";
            return true;
        }

        icon = effect.icon;
        title = string.IsNullOrWhiteSpace(data.itemName) ? "Item" : TabMenuUI.EnglishItemName(data.itemName);
        switch (effect.lootType)
        {
            case LootType.Health:
                body = "Recupera vida.\nPrecio: " + data.price + " scrap.";
                break;
            case LootType.Key:
                body = "Ganzúa para la puerta de la tienda.\nPrecio: " + data.price + " scrap.";
                break;
            default:
                body = "Precio: " + data.price + " scrap.";
                break;
        }

        return true;
    }
}