using UnityEngine;
using UnityEngine.UI;

public sealed class GroupVisibilityRow : MonoBehaviour
{
    [SerializeField] private Toggle visibilityToggle;
    [SerializeField] private Text groupLabel;

    private GameObject groupRoot;

    public void Bind(SceneFromFile.ImportedGeometryGroup group)
    {
        Unbind();
        groupRoot = group.Root;
        groupLabel.text = $"#{group.Sequence}  Object {group.GroupId} ({group.Occurrence})";
        visibilityToggle.SetIsOnWithoutNotify(groupRoot != null && groupRoot.activeSelf);
        visibilityToggle.onValueChanged.AddListener(SetGroupVisibility);
    }

    public void Unbind()
    {
        visibilityToggle.onValueChanged.RemoveListener(SetGroupVisibility);
        groupRoot = null;
    }

    private void SetGroupVisibility(bool visible)
    {
        if (groupRoot != null)
            groupRoot.SetActive(visible);
    }
}
