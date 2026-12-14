using System.Collections;
using UnityEngine;

/// <summary>
/// 敵AIと独立した仮HP処理。
/// 敵担当の正式実装後もIDamageableを維持すれば、弾側を変更せず接続できる。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyHealth : MonoBehaviour, IDamageable
{
    [SerializeField, Min(1)] private int maxHealth = 5;
    [SerializeField, Min(0.01f)] private float hitFlashDuration = 0.08f;

    [Header("撃破エフェクト")]
    [SerializeField] private GameObject defeatedEffectPrefab;
    [SerializeField] private Vector3 defeatedEffectOffset = new Vector3(0f, 0.8f, 0f);
    [SerializeField, Min(0.01f)] private float defeatedEffectScale = 1f;
    [Tooltip("生成したエフェクトを削除するまでの秒数。Prefabの再生時間より長くする。")]
    [SerializeField, Min(0.1f)] private float defeatedEffectLifetime = 5f;
    private bool defeatedEffectPlayed;
    private bool receivedCoopHealth;

    private int currentHealth;
    private Coroutine hitFlashCoroutine;

    private bool initialized;
	private readonly System.Collections.Generic.Dictionary<Material, Color>
	flashColors = new System.Collections.Generic.Dictionary<Material, Color>();

	
	public int CurrentHealth { get { EnsureInitialized(); return currentHealth; } }
    public int MaxHealth => maxHealth;

    public void ApplyCoopHealth(int value)
    {
        ApplyCoopHealth(value, maxHealth, value > 0);
    }

    // Called only for a host snapshot; never sends damage back to the host.
    public void ApplyCoopHealth(int value, int synchronizedMax, bool active)
    {
        EnsureInitialized();
        int previous = currentHealth;
        if (synchronizedMax > 0) maxHealth = synchronizedMax;
        currentHealth = Mathf.Clamp(value, 0, maxHealth);
        GameObject root = EnemyObject();
        bool observedAlive = receivedCoopHealth && previous > 0 && root.activeInHierarchy;
        receivedCoopHealth = true;
        if (!active || currentHealth == 0)
        {
            // 最初の同期で既に死んでいた敵や、単なる非表示には再生しない。
            if (currentHealth == 0)
            {
                if (observedAlive) PlayDefeatedEffect(root);
                else defeatedEffectPlayed = true;
            }
            if (root.activeSelf) root.SetActive(false);
            return;
        }
        defeatedEffectPlayed = false;
        if (!root.activeSelf) root.SetActive(true);
        if (currentHealth < previous) PlayHitFlash();
    }

    private void Awake()
    {
        EnsureInitialized();
        if (GetComponent<EnemyHealthBar>() == null)
            gameObject.AddComponent<EnemyHealthBar>();
    }

    private void EnsureInitialized()
    {
        if (initialized) return;
        initialized = true;
        maxHealth = Mathf.Max(1, maxHealth);
        currentHealth = maxHealth;
    }

    // 包囲撃破は火・水など通常攻撃の条件とは分ける。ホストだけがHPを確定する。
    public bool TryDefeatByThread()
    {
        EnsureInitialized();
        var session = CoopGameSession.Instance;
        if (session != null)
        {
            if (!session.IsHost || !session.Ready || session.Cleared) return false;
        }
        else
        {
            var client = FindObjectOfType<WebSocketClient>();
            if (client != null && client.enableCoreCoop) return false;
        }
        if (currentHealth <= 0 || !gameObject.activeInHierarchy) return false;
        currentHealth = 0;
        OnDefeated();
        return true;
    }

    public void TakeDamage(int damage, AttackElement element)
    {
        if (AttackTargetCondition.AllowsTarget(transform, element)) TakeDamage(damage);
    }

    public void TakeDamage(int damage)
    {
        EnsureInitialized();
        if (CoopGameSession.Instance != null && !CoopGameSession.Instance.IsHost) return;
        var condition = GetComponentInParent<AttackTargetCondition>();
        if (condition != null && !condition.AttackAllowed) return;
        if (damage <= 0 || currentHealth <= 0) return;

        currentHealth = Mathf.Max(0, currentHealth - damage);
        PlayHitFlash();

        Debug.Log($"[EnemyHealth] {name}: {currentHealth}/{maxHealth}");
        
        if (currentHealth == 0)
            OnDefeated();
    }

	private void PlayHitFlash()
	{
		if (hitFlashCoroutine == null && isActiveAndEnabled)
			hitFlashCoroutine = StartCoroutine(FlashOnHit());
	}

	private IEnumerator FlashOnHit()
	{
		RestoreFlashColors();

		foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
		{
			// 敵が持っているコアは点滅させない。
			if (renderer.GetComponentInParent<Core>() != null)
				continue;

			foreach (Material material in renderer.materials)
			{
				if (material == null || flashColors.ContainsKey(material))
					continue;

				string property = material.HasProperty("_BaseColor")
					? "_BaseColor"
					: "_Color";

				if (!material.HasProperty(property))
					continue;

				flashColors.Add(material, material.GetColor(property));
				material.SetColor(property, Color.white);
			}
		}

		yield return new WaitForSeconds(hitFlashDuration);

		RestoreFlashColors();
		hitFlashCoroutine = null;
	}

	private void RestoreFlashColors()
	{
		foreach (var entry in flashColors)
		{
			Material material = entry.Key;
			if (material == null) continue;

			string property = material.HasProperty("_BaseColor")
				? "_BaseColor"
				: "_Color";

			if (material.HasProperty(property))
				material.SetColor(property, entry.Value);
		}

		flashColors.Clear();
	}

	private void OnDisable()
	{
		if (hitFlashCoroutine != null)
		{
			StopCoroutine(hitFlashCoroutine);
			hitFlashCoroutine = null;
		}

		// 撃破などでコルーチンが途中終了しても元に戻す。
		RestoreFlashColors();
	}

	private void OnDefeated()
    {
        // 倒した敵が持つコアだけを解放する。他の敵やプレイヤーのコアには触れない。
        GameObject root = EnemyObject();
        foreach (Core core in root.GetComponentsInChildren<Core>(true))
            if (core != null && core.carrier == root.transform) core.ResetCore();

        // HP0のまま見た目とAIだけ残って動く状態にしない。
        PlayDefeatedEffect(root);
        Debug.Log($"[EnemyHealth] {name}を倒しました");
        EnemyObject().SetActive(false);
    }

    private void PlayDefeatedEffect(GameObject root)
    {
        if (defeatedEffectPlayed) return;
        defeatedEffectPlayed = true;
        SoundManager.Instance?.PlayEnemyDefeat();
        if (defeatedEffectPrefab == null || root == null) return;
        // 敵の子にはしない。敵が無効になってもエフェクトの再生を継続する。
        GameObject effect = Instantiate(defeatedEffectPrefab,
            root.transform.TransformPoint(defeatedEffectOffset), defeatedEffectPrefab.transform.rotation);
        effect.transform.localScale = defeatedEffectPrefab.transform.localScale * Mathf.Max(0.01f, defeatedEffectScale);
        if (!effect.activeSelf) effect.SetActive(true);
        Destroy(effect, Mathf.Max(0.1f, defeatedEffectLifetime));
    }

    private GameObject EnemyObject()
    {
        EnemyManager ai = GetComponentInParent<EnemyManager>();
        GameObject enemyObject = ai != null ? ai.gameObject : gameObject;
        if (ai == null)
        {
            for (Transform t = transform; t != null; t = t.parent)
                if (t.tag == "Enemy" || t.tag == "StrongEnemy") { enemyObject = t.gameObject; break; }
        }
        return enemyObject;
    }
}
