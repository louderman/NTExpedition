using TMPro;
using UnityEngine;

// Renders a ScriptableObject variable's value into a TMP text.
// Intended response target for an IntGameEventListener (inspector-wired) so the HUD is updated by
// the shared event channel rather than by polling a manager singleton.
public class IntVariableText : MonoBehaviour
{
    [SerializeField] private TMP_Text text;
    [SerializeField] private IntVariable source;
    [SerializeField] private string prefix = "";

    public void SetText(int value)
    {
        if (text == null) text = GetComponent<TMP_Text>();
        if (text == null) return;
        text.text = string.IsNullOrEmpty(prefix) ? value.ToString() : prefix + value;
    }

    private UnityEngine.UI.Image scorePanel;

    internal bool AttachScoreToToolbar(Transform toolbar, Vector2 position)
        => StyleScore(toolbar, position, new Vector2(108, GameplayUiStyle.ToolbarHeight), GameplayUiStyle.ToolbarFontSize);

    bool StyleScore(Transform toolbar, Vector2 position, Vector2 size, float fontSize)
    {
        if (prefix != "Score: ") return false;
        if (text == null) text = GetComponent<TMP_Text>();
        if (text == null) return false;
        if (scorePanel == null)
        {
            scorePanel = GameplayUiStyle.Block(toolbar, "Score HUD", GameplayUiStyle.Panel);
            GameplayUiStyle.Frame(scorePanel, GameplayUiStyle.Panel, GameplayUiStyle.Edge);
            text.rectTransform.SetParent(scorePanel.transform, false);
        }
        else scorePanel.transform.SetParent(toolbar, false);
        GameplayUiStyle.Place(scorePanel.rectTransform, Vector2.one, position, size);
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = fontSize;
        text.margin = Vector4.zero;
        text.enableAutoSizing = false;
        text.alignment = TextAlignmentOptions.Center;
        text.color = GameplayUiStyle.Text;
        GameplayUiStyle.Place(text.rectTransform, Vector2.one * .5f, Vector2.zero, size);
        text.raycastTarget = false;
        return true;
    }

    void Start()
    {
        if (scorePanel == null && prefix == "Score: ")
        {
            if (text == null) text = GetComponent<TMP_Text>();
            if (text != null) StyleScore(text.transform.parent, new Vector2(-18, -15), new Vector2(94, 25), 13);
        }
        if (source != null) SetText(source.Value);
    }
}
