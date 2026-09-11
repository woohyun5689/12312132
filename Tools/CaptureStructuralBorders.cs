// Run with: unity command --project-path . eval_file --file Tools/CaptureStructuralBorders.cs
var stage=UnityEngine.Object.FindFirstObjectByType<MagneticSpearPrototype.FoundryStageController>();
var route=UnityEngine.Object.FindFirstObjectByType<MagneticSpearPrototype.FoundryCampaignRoute>();
var camera=stage.stageCamera;
var backdrop=stage.GetComponentInChildren<MagneticSpearPrototype.FoundryBackdropLayers>();
var oldPosition=camera.transform.position;
var oldSize=camera.orthographicSize;
var oldAspect=camera.aspect;
var oldTarget=camera.targetTexture;
var oldActive=UnityEngine.RenderTexture.active;
var target=UnityEngine.RenderTexture.GetTemporary(1600,900,24);
UnityEngine.Texture2D texture=null;
var paths=new System.Collections.Generic.List<string>();
try {
 foreach(int room in new [] {8,16}) {
  var section=route.sections.Single(s=>s.roomNumber==room);
  var foot=section.safeLandings[0];
  camera.transform.position=new UnityEngine.Vector3(foot.x+3f,foot.y+4f,-10);
  camera.orthographicSize=stage.cameraOrthographicSize;
  camera.aspect=16f/9f;
  camera.targetTexture=target;
  if(backdrop) backdrop.RefreshPositions();
  camera.Render(); UnityEngine.RenderTexture.active=target;
  texture=new UnityEngine.Texture2D(1600,900,UnityEngine.TextureFormat.RGB24,false);
  texture.ReadPixels(new UnityEngine.Rect(0,0,1600,900),0,0); texture.Apply();
  string path="Assets/output/StructuralBorders/room"+room.ToString("00")+"_final.png";
  System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
  System.IO.File.WriteAllBytes(path,texture.EncodeToPNG()); paths.Add(path);
  UnityEngine.Object.DestroyImmediate(texture); texture=null;
 }
 return string.Join("\n",paths);
} finally {
 camera.targetTexture=oldTarget; camera.orthographicSize=oldSize; camera.aspect=oldAspect;
 camera.transform.position=oldPosition; if(backdrop) backdrop.RefreshPositions();
 UnityEngine.RenderTexture.active=oldActive; UnityEngine.RenderTexture.ReleaseTemporary(target);
 if(texture) UnityEngine.Object.DestroyImmediate(texture);
}