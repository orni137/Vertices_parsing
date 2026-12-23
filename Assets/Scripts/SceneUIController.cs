using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class SceneUIController : MonoBehaviour
{
    [Header("Camera")]
    [SerializeField] private FlyThrough flyThrough;
    [SerializeField] private Slider moveSpeedSlider;

    [Header("Canvas to show / hide with Ctrl+F1")]
    [SerializeField] private GameObject canvasRoot;

    [Header("Geometry groups")]
    [SerializeField] private SceneFromFile sceneFromFile;
    [SerializeField] private ScrollRect groupScrollView;
    [SerializeField] private GroupVisibilityRow groupRowPrefab;

    private readonly List<GroupVisibilityRow> groupRows = new List<GroupVisibilityRow>();

    private void OnEnable()
    {
        if (sceneFromFile == null)
            return;

        sceneFromFile.ImportedGroupsChanged += RebuildGroupList;
        RebuildGroupList(sceneFromFile.ImportedGroups);
    }

    private void OnDisable()
    {
        if (sceneFromFile != null)
            sceneFromFile.ImportedGroupsChanged -= RebuildGroupList;

        ClearGroupRows();
    }

    private void RebuildGroupList(IReadOnlyList<SceneFromFile.ImportedGeometryGroup> groups)
    {
        ClearGroupRows();
        if (groupScrollView == null || groupScrollView.content == null || groupRowPrefab == null)
            return;

        RectTransform content = groupScrollView.content;
        foreach (var group in groups)
        {
            GroupVisibilityRow row = Instantiate(groupRowPrefab, content, false);
            row.Bind(group);
            groupRows.Add(row);
        }

        groupScrollView.StopMovement();
        content.anchoredPosition = Vector2.zero;
        if (groupScrollView.isActiveAndEnabled)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            groupScrollView.verticalNormalizedPosition = 1f;
        }
    }

    private void ClearGroupRows()
    {
        foreach (GroupVisibilityRow row in groupRows)
        {
            if (row == null)
                continue;

            row.Unbind();
            row.gameObject.SetActive(false);
            Destroy(row.gameObject);
        }

        groupRows.Clear();
    }

    private void Start()
    {
        if (flyThrough == null)
            flyThrough = FindFirstObjectByType<FlyThrough>();

        if (flyThrough != null && moveSpeedSlider != null)
        {
            // Устанавливаем на слайдере текущую скорость камеры.
            moveSpeedSlider.SetValueWithoutNotify(flyThrough.moveSpeed);
        }
    }

    private void Update()
    {
        // Ctrl + F1 — показать или скрыть Canvas.
        if (Input.GetKey(KeyCode.LeftControl) &&
            Input.GetKeyDown(KeyCode.F1))
        {
            ToggleCanvas();
        }
    }

    // Изменение скорости камеры через Slider.
    // Подключить к Slider -> On Value Changed (Single).
    public void SetMoveSpeed(float value)
    {
        if (flyThrough == null)
            flyThrough = FindFirstObjectByType<FlyThrough>();

        if (flyThrough == null)
        {
            Debug.LogWarning("SceneUIController: компонент FlyThrough не найден.");
            return;
        }

        flyThrough.moveSpeed = value;
    }

    // Показать или скрыть Canvas.
    public void ToggleCanvas()
    {
        if (canvasRoot == null)
        {
            Debug.LogWarning("SceneUIController: назначьте Canvas Root в Inspector.");
            return;
        }

        canvasRoot.SetActive(!canvasRoot.activeSelf);
    }

}
