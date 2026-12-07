using UnityEngine;

// Maps (role, stage) to the enemy model, so one prefab can show the right art for any role and stage.
// The asset lives at Assets/Resources/Enemies/EnemyModelCatalog.asset (built by Tools > Enemies > Build Enemy Model Catalog).
[CreateAssetMenu(menuName = "Enemies/Model Catalog")]
public class EnemyModelCatalog : ScriptableObject
{
    [System.Serializable]
    public class Entry
    {
        public EnemyIdentity.EnemyRole role;
        public EnemyIdentity.EnemyStage stage;
        public GameObject model;
    }

    public Entry[] entries = new Entry[0];

    public GameObject Find(EnemyIdentity.EnemyRole role, EnemyIdentity.EnemyStage stage)
    {
        foreach (Entry e in entries)
            if (e.model != null && e.role == role && e.stage == stage) return e.model;
        return null;
    }
}

public static class EnemyModelSwap
{
    const string CatalogPath = "Enemies/EnemyModelCatalog";
    static EnemyModelCatalog catalog;

    // Puts the model for this enemy's role and stage under it and hides the placeholder capsule.
    // Returns the spawned model, or null when there is no model for it (the capsule stays).
    public static GameObject Apply(EnemyIdentity id)
    {
        if (catalog == null) catalog = Resources.Load<EnemyModelCatalog>(CatalogPath);
        if (catalog == null) return null;

        // battle enemies: the stage comes from the overworld enemy that started the fight
        // (the prefabs themselves are all saved as Stage1, and that value also drives their stats, so it is left alone)
        EnemyIdentity.EnemyStage stage = id.stage;
        GameManager gm = GameManager.Instance;
        if (gm != null && gm.hasPendingEnemy && id.GetComponentInParent<EnemyState>() != null)
            stage = gm.pendingEnemyStage;

        GameObject prefab = catalog.Find(id.role, stage);
        if (prefab == null) return null;

        Transform t = id.transform;
        GameObject model = Object.Instantiate(prefab, t);
        model.name = prefab.name;

        // the model FBXs are imported with no Avatar, so Unity gives them no Animator: add one
        // (the Idle/Walk/Attack clips bind to the bones by path, so this works without an avatar)
        if (model.GetComponentInChildren<Animator>() == null) model.AddComponent<Animator>();

        // keep the model at true 1:1 size even if the parent is scaled
        Vector3 s = t.lossyScale;
        model.transform.localScale = new Vector3(s.x != 0f ? 1f / s.x : 1f, s.y != 0f ? 1f / s.y : 1f, s.z != 0f ? 1f / s.z : 1f);

        // stand the model's feet on the bottom of the placeholder capsule
        float bottomY = t.position.y;
        CapsuleCollider cap = id.GetComponent<CapsuleCollider>();
        if (cap != null && cap.direction == 1) bottomY = t.TransformPoint(cap.center - Vector3.up * (cap.height * 0.5f)).y;
        model.transform.position = new Vector3(t.position.x, bottomY, t.position.z);
        model.transform.rotation = t.rotation * Quaternion.Euler(0f, id.modelYaw, 0f);

        // hide the capsule's mesh (its collider stays for physics and clicking)
        MeshRenderer capsuleMesh = id.GetComponent<MeshRenderer>();
        if (capsuleMesh != null) capsuleMesh.enabled = false;

        // hand it the shared Idle/Walk/Attack controller now, so battle enemies idle before their first attack
        // EnemyAnimator.Prepare(id.gameObject);

        return model;
    }
}
