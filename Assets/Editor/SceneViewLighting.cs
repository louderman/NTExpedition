using System.Collections.Generic;
using UnityEditor;

[InitializeOnLoad]
static class SceneViewLighting
{
    static readonly HashSet<SceneView> InitializedViews = new();

    static SceneViewLighting()
    {
        SceneView.duringSceneGui += SetLightingDefault;
    }

    static void SetLightingDefault(SceneView view)
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode && InitializedViews.Add(view))
            view.sceneLighting = false;
    }
}
