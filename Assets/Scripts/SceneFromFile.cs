using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

public class SceneFromFile : MonoBehaviour
{
    public readonly struct ImportedGeometryGroup
    {
        public readonly int GroupId;
        public readonly int Occurrence;
        public readonly int Sequence;
        public readonly GameObject Root;

        public ImportedGeometryGroup(int groupId, int occurrence, int sequence, GameObject root)
        {
            GroupId = groupId;
            Occurrence = occurrence;
            Sequence = sequence;
            Root = root;
        }
    }

    public IReadOnlyList<ImportedGeometryGroup> ImportedGroups { get; private set; } =
        Array.Empty<ImportedGeometryGroup>();

    public event Action<IReadOnlyList<ImportedGeometryGroup>> ImportedGroupsChanged;

    private bool isLoading;
    private int loadingPercent = -1;
    private const int ProgressIntervalMs = 100;
    private static readonly CultureInfo FileCulture = CultureInfo.GetCultureInfo("en-GB");

    const int nOfTriLists = 8;

    List<GameObject> geomObjList = new List<GameObject>();
    List<GameObject> pointList = new List<GameObject>();
    List<Transform>[] linesList = new List<Transform>[nOfTriLists];
    List<Vector3>[] trianglesListArray = new List<Vector3>[nOfTriLists];

    public Material[] materials = new Material[nOfTriLists];
    public Material pointMaterial;
    public GameObject pointObj;
    public Transform pointCloud, edgeMesh;
    public float sceneScale = 3.0f;
    [Header("Camera reset after loading")]
    public Camera sceneCamera;

    bool firstPoint = true;
    Vector3 baseVect = Vector3.zero;
    string[] substr;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void OpenTextFileDialog();
#endif

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    // Native Windows "Open File" dialog. No third-party package required.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENFILENAME
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;

        public IntPtr lpstrFilter;
        public IntPtr lpstrCustomFilter;

        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;

        public IntPtr lpstrInitialDir;
        public IntPtr lpstrTitle;

        public int Flags;
        public short nFileOffset;
        public short nFileExtension;

        public IntPtr lpstrDefExt;

        public IntPtr lCustData;
        public IntPtr lpfnHook;

        public IntPtr lpTemplateName;

        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    private const int OFN_NOCHANGEDIR = 0x00000008;
    private const int OFN_PATHMUSTEXIST = 0x00000800;
    private const int OFN_FILEMUSTEXIST = 0x00001000;
    private const int OFN_EXPLORER = 0x00080000;

    [DllImport("comdlg32.dll", ExactSpelling = true, EntryPoint = "GetOpenFileNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileName(ref OPENFILENAME ofn);

    [DllImport("comdlg32.dll", ExactSpelling = true)]
    private static extern uint CommDlgExtendedError();
#endif

    void Start()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 20;

        for (int i = 0; i < nOfTriLists; i++)
        {
            trianglesListArray[i] = new List<Vector3>();
            linesList[i] = new List<Transform>();
        }

        // Файл теперь выбирается пользователем кнопкой SelectFile().
        // Автоматической загрузки из Resources больше нет.
    }

    // Назначь этот метод событию OnClick кнопки Unity UI.
    public void SelectFile()
    {
        if (isLoading)
            return;

#if UNITY_WEBGL && !UNITY_EDITOR
        // Вызов должен происходить непосредственно из пользовательского клика.
        OpenTextFileDialog();

#elif UNITY_EDITOR
        string path = EditorUtility.OpenFilePanel(
            "Выберите файл сцены", "", "log");

        if (!string.IsNullOrEmpty(path))
            LoadFileFromDisk(path);

#elif UNITY_STANDALONE_WIN
        string path = OpenWindowsFileDialog();

        if (!string.IsNullOrEmpty(path))
            LoadFileFromDisk(path);

#else
        Debug.LogError("Выбор внешнего файла реализован для Unity Editor, Windows и WebGL.");
#endif
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    private string OpenWindowsFileDialog()
    {
        OPENFILENAME ofn = new OPENFILENAME();

        try
        {
            ofn.lStructSize = Marshal.SizeOf(typeof(OPENFILENAME));
            ofn.nMaxFile = 32768; // WinAPI counts UTF-16 characters, including the terminator.
            ofn.lpstrFile = Marshal.AllocHGlobal(ofn.nMaxFile * sizeof(char));
            Marshal.WriteInt16(ofn.lpstrFile, 0);
            ofn.lpstrFilter = Marshal.StringToHGlobalUni(
                "Логи (*.log)\0*.log\0Текстовые файлы (*.txt)\0*.txt\0Все файлы (*.*)\0*.*\0\0");
            ofn.nFilterIndex = 1;
            ofn.lpstrInitialDir = Marshal.StringToHGlobalUni(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            ofn.lpstrTitle = Marshal.StringToHGlobalUni("Выберите файл сцены");
            ofn.Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST |
                        OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR;

            if (GetOpenFileName(ref ofn))
                return Marshal.PtrToStringUni(ofn.lpstrFile);

            uint error = CommDlgExtendedError();
            if (error != 0)
                Debug.LogError($"Не удалось открыть диалог выбора файла (Win32 0x{error:X}).");
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(ofn.lpstrFile);
            Marshal.FreeHGlobal(ofn.lpstrFilter);
            Marshal.FreeHGlobal(ofn.lpstrInitialDir);
            Marshal.FreeHGlobal(ofn.lpstrTitle);
        }
    }
#endif

    private async void LoadFileFromDisk(string path)
    {
        OnTextFileReadStarted();
        try
        {
            var token = destroyCancellationToken;
            await Awaitable.NextFrameAsync(token);
            string content = await File.ReadAllTextAsync(path, Encoding.UTF8, token);
            token.ThrowIfCancellationRequested();
            OnTextFileLoaded(content);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            OnTextFileError("Не удалось прочитать файл: " + e.Message);
        }
    }

    // Этот метод вызывается JavaScript в WebGL.
    // В Editor/Windows его вызывает LoadFileFromDisk().
    public void OnTextFileReadStarted()
    {
        isLoading = true;
        loadingPercent = -1;
    }

    public async void OnTextFileLoaded(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            OnTextFileError("Выбранный файл пуст.");
            return;
        }

        isLoading = true;
        loadingPercent = 0;
        IReadOnlyList<ImportedGeometryGroup> groups;
        try
        {
            await Awaitable.NextFrameAsync(destroyCancellationToken);
            ResetParsedScene();
            groups = await ReadStrings(content);
            ResetCamera();
            Debug.Log("Файл сцены успешно загружен.");
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            groups = Array.Empty<ImportedGeometryGroup>();
            OnTextFileError("Ошибка разбора файла: " + e.Message);
        }

        isLoading = false;
        ImportedGroups = groups;
        ImportedGroupsChanged?.Invoke(ImportedGroups);
    }

    public void OnTextFileError(string error)
    {
        isLoading = false;
        Debug.LogError("SceneFromFile: " + error);
    }

    private void ResetCamera()
    {
        // Если камера не назначена в Inspector, ищем Main Camera.
        Camera cam = sceneCamera != null ? sceneCamera : Camera.main;

        if (cam == null)
        {
            Debug.LogWarning("SceneFromFile: камера не назначена и Camera.main не найдена.");
            return;
        }

        // Важно сбросить не только Transform, но и сохранённые координаты
        // сглаживания в FlyThrough, иначе FixedUpdate вернёт камеру назад.
        FlyThrough flyThrough = cam.GetComponent<FlyThrough>();
        if (flyThrough == null)
            flyThrough = cam.GetComponentInParent<FlyThrough>();

        if (flyThrough != null)
            flyThrough.ResetCamera();
        else
        {
            cam.transform.position = Vector3.zero;
            cam.transform.rotation = Quaternion.identity;
        }
    }

    private void ResetParsedScene()
    {
        foreach (GameObject obj in geomObjList)
            if (obj != null) Destroy(obj);

        foreach (GameObject point in pointList)
            if (point != null) Destroy(point);

        for (int i = 0; i < nOfTriLists; i++)
        {
            foreach (Transform line in linesList[i])
                if (line != null) Destroy(line.gameObject);

            linesList[i].Clear();
            trianglesListArray[i].Clear();
        }

        if (pointCloud != null)
            Destroy(pointCloud.gameObject);

        geomObjList.Clear();
        pointList.Clear();
        pointCloud = null;

        firstPoint = true;
        baseVect = Vector3.zero;
    }

    void checkBase(ref Vector3 vect)
    {
        if (firstPoint)
        {
            firstPoint = false;
            baseVect = vect;
        }

        vect -= baseVect;
    }

    GameObject makeObject(int n)
    {
        GameObject geomObj = new GameObject("GeomObj" + geomObjList.Count.ToString());
        geomObj.transform.localRotation = Quaternion.identity;
        geomObj.AddComponent<MeshFilter>();

        Mesh layerMesh = new Mesh();
        Vector3[] newVertices = new Vector3[trianglesListArray[n].Count];
        int[] newTriangles = new int[trianglesListArray[n].Count];

        for (int i = 0; i < trianglesListArray[n].Count; i++)
        {
            newVertices[i] = trianglesListArray[n][i];
            newTriangles[i] = i;
        }

        trianglesListArray[n].Clear();

        layerMesh.vertices = newVertices;
        layerMesh.triangles = newTriangles;

        layerMesh.RecalculateNormals();
        layerMesh.RecalculateBounds();

        geomObj.GetComponent<MeshFilter>().mesh = layerMesh;
        geomObj.AddComponent<MeshRenderer>();
        geomObj.GetComponent<MeshRenderer>().material = materials[n];

        foreach (Transform line in linesList[n])
            line.transform.SetParent(geomObj.transform);

        linesList[n].Clear();
        geomObjList.Add(geomObj);
        return geomObj;
    }

    void startPointCloud()
    {
        GameObject go = new GameObject("Point Cloud ");
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;
        pointCloud = go.transform;
    }

    int parseInt(string str)
    {
        return int.Parse(str, FileCulture);
    }

    void addTriangle(int n)
    {
        IFormatProvider provider = FileCulture;

        for (int j = 1; j <= 3; j++)
        {
            Vector3 vert = new Vector3();
            string[] substr_loc = substr[j].Split('(', ';', ')');
            vert.x = float.Parse(substr_loc[1], provider);
            vert.y = float.Parse(substr_loc[2], provider);
            vert.z = float.Parse(substr_loc[3], provider);

            vert *= sceneScale;
            checkBase(ref vert);

            trianglesListArray[n].Add(vert);
        }
    }

    void addLine(int n)
    {
        Transform line = Instantiate(edgeMesh, new Vector3(0, 0, 0), Quaternion.identity);

        IFormatProvider provider = FileCulture;
        Vector3 vert1 = new Vector3();
        string[] substr_loc = substr[1].Split('(', ';', ')');
        vert1.x = float.Parse(substr_loc[1], provider);
        vert1.y = float.Parse(substr_loc[2], provider);
        vert1.z = float.Parse(substr_loc[3], provider);
        vert1 *= sceneScale;
        checkBase(ref vert1);

        Vector3 vert2 = new Vector3();
        substr_loc = substr[2].Split('(', ';', ')');
        vert2.x = float.Parse(substr_loc[1], provider);
        vert2.y = float.Parse(substr_loc[2], provider);
        vert2.z = float.Parse(substr_loc[3], provider);
        vert2 *= sceneScale;
        checkBase(ref vert2);

        Vector3 axis = vert2 - vert1;
        line.position = vert1 + 0.5f * axis;
        line.rotation = Quaternion.LookRotation(axis) * Quaternion.Euler(90, 0, 0);
        line.localScale = new Vector3(0.4f, 0.5f * axis.magnitude, 0.4f);
        line.name = "Line";
        line.GetComponent<MeshRenderer>().material = materials[n];

        linesList[n].Add(line);
    }

    void createPoint()
    {
        IFormatProvider provider = FileCulture;

        Vector3 vert = new Vector3();
        string[] substr_loc = substr[1].Split('(', ';', ')');
        vert.x = float.Parse(substr_loc[1], provider);
        vert.y = float.Parse(substr_loc[2], provider);
        vert.z = float.Parse(substr_loc[3], provider);

        vert *= sceneScale;
        checkBase(ref vert);

        float scale = float.Parse(substr[2], provider) * sceneScale * 25;

        GameObject point = Instantiate(pointObj, vert, Quaternion.identity, pointCloud);
        point.transform.localScale = new Vector3(scale, scale, scale);
        point.GetComponent<MeshRenderer>().material = pointMaterial;

        pointList.Add(point);
    }

    private async Awaitable<IReadOnlyList<ImportedGeometryGroup>> ReadStrings(string wholeFile)
    {
        string[] fLines = wholeFile.Split('\r', '\n');
        var completedGroups = new List<(int GroupId, int FirstRecord, GameObject Root)>();
        var firstTriangle = new int?[nOfTriLists];
        var firstLine = new int?[nOfTriLists];
        var token = destroyCancellationToken;
        var budget = System.Diagnostics.Stopwatch.StartNew();

        for (int i = 0; i < fLines.Length; i++)
        {
            if (i % 32 == 0 && budget.ElapsedMilliseconds >= ProgressIntervalMs)
            {
                loadingPercent = (int)(100L * i / fLines.Length);
                await Awaitable.NextFrameAsync(token);
                budget.Restart();
            }
            if (fLines[i].Length >= 27)
                fLines[i] = fLines[i].Remove(0, 27);

            if (fLines[i].Length == 0)
                continue;

            substr = fLines[i].Split('\t');

            if (substr[0] == "3D_object")
            {
                int groupId = parseInt(substr[1]);
                trianglesListArray[groupId].Clear();
                // A declaration clears triangles only. Buffered lines still belong to the next end.
                firstTriangle[groupId] = null;
            }

            if (substr[0] == "point_cloud")
                startPointCloud();

            if (substr[0] == "triangle")
            {
                int groupId = parseInt(substr[4]);
                addTriangle(groupId);
                firstTriangle[groupId] ??= i;
            }

            if (substr[0] == "line")
            {
                int groupId = parseInt(substr[3]);
                addLine(groupId);
                firstLine[groupId] ??= i;
            }

            if (substr[0] == "point")
                createPoint();

            if (substr[0] == "end")
            {
                int groupId = parseInt(substr[1]);
                GameObject root = makeObject(groupId);
                int firstRecord = Math.Min(firstTriangle[groupId] ?? i, firstLine[groupId] ?? i);
                completedGroups.Add((groupId, firstRecord, root));
                firstTriangle[groupId] = null;
                firstLine[groupId] = null;
            }
        }

        completedGroups.Sort((left, right) => left.FirstRecord.CompareTo(right.FirstRecord));
        var occurrences = new int[nOfTriLists];
        var groups = new List<ImportedGeometryGroup>(completedGroups.Count);
        foreach (var group in completedGroups)
        {
            int occurrence = ++occurrences[group.GroupId];
            group.Root.name = $"GeomObj_{group.GroupId}_{occurrence}";
            groups.Add(new ImportedGeometryGroup(group.GroupId, occurrence, groups.Count + 1, group.Root));
        }

        return groups.AsReadOnly();
    }

    private void OnGUI()
    {
        if (!isLoading)
            return;

        float width = Mathf.Min(240f, Screen.width);
        var panel = new Rect((Screen.width - width) / 2f, (Screen.height - 64f) / 2f, width, 64f);
        GUI.Box(panel, loadingPercent < 0 ? "Reading file…" : $"Loading objects… {loadingPercent}%");
        var track = new Rect(panel.x + 16f, panel.y + 39f, width - 32f, 6f);
        GUI.Box(track, GUIContent.none);
        float fraction = loadingPercent < 0 ? 0.25f : loadingPercent / 100f;
        float offset = loadingPercent < 0 ? Mathf.PingPong(Time.unscaledTime, 1f) * 0.75f : 0f;
        GUI.DrawTexture(new Rect(track.x + offset * track.width, track.y, track.width * fraction, track.height),
            Texture2D.whiteTexture);
    }
}
