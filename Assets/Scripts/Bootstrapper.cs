using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Ensures the system manager prefab persists across scenes and loads the initial runtime scene.
/// Attach this to an object inside the Bootstrap scene.
/// </summary>
public class Bootstrapper : MonoBehaviour
{
    [SerializeField] private GameObject sceneSystemRoot;
    [SerializeField] private GameObject systemRootPrefab;
    [SerializeField] private bool instantiateIfMissing = true;
    [SerializeField] private bool destroyDuplicateManagers = true;
    [SerializeField] private string initialSceneName = "Calibration";
    [SerializeField] private bool loadInitialSceneOnStart = true;

    private static GameObject _persistentSystemRoot;

    private void OnEnable()
    {
        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= HandleSceneLoaded;
    }

    private void Awake()
    {
        EnsureSystemRoot();
    }

    private void Start()
    {
        if (loadInitialSceneOnStart && !string.IsNullOrEmpty(initialSceneName))
        {
            SceneManager.LoadSceneAsync(initialSceneName, LoadSceneMode.Single);
        }
    }

    private void EnsureSystemRoot()
    {
        if (_persistentSystemRoot != null)
        {
            if (destroyDuplicateManagers && sceneSystemRoot != null && sceneSystemRoot != _persistentSystemRoot)
            {
                Destroy(sceneSystemRoot);
            }

            return;
        }

        var target = sceneSystemRoot;

        if (target == null && instantiateIfMissing && systemRootPrefab != null)
        {
            target = Instantiate(systemRootPrefab);
        }

        if (target == null)
        {
            Debug.LogError("Bootstrapper: System root is not assigned and no prefab was provided.");
            return;
        }

        _persistentSystemRoot = target.transform.root.gameObject;
        DontDestroyOnLoad(_persistentSystemRoot);
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!destroyDuplicateManagers || _persistentSystemRoot == null)
        {
            return;
        }

        var managers = FindObjectsOfType<DeviceManager>(true);
        foreach (var manager in managers)
        {
            var root = manager.transform.root.gameObject;
            if (root == _persistentSystemRoot)
            {
                continue;
            }

            if (root.scene == scene)
            {
                Debug.LogWarning($"Bootstrapper: Destroying duplicate SystemRoot in scene '{scene.name}'.", root);
                Destroy(root);
            }
        }
    }
}
