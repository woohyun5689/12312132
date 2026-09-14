// Run through eval_file in live Play. Uses disposable remote fixtures and
// production throw/collision/traversal methods; never advances the live scene.
if (!UnityEditor.EditorApplication.isPlaying) throw new Exception("Use Play mode.");
const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
const System.Reflection.BindingFlags StaticFlags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var manager = MagneticSpearPrototype.MagneticGameManager.Instance;
if (!manager) throw new Exception("Initialized manager required.");
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
bool dirty = scene.isDirty; int roots = scene.rootCount;
var livePosition = manager.Player.transform.position;
var liveVelocity = manager.Player.Velocity;
float scale = Time.timeScale;
var cameraProperty = typeof(MagneticSpearPrototype.PrototypeCamera2D).GetProperty("Instance", StaticFlags);
var liveCamera = cameraProperty.GetValue(null);
var origin = new Vector3(28000f, 28000f, 0f);
var results = new List<string>();
var captures = new List<string>();
var created = new List<GameObject>();
var output = "output/TraversalFeedback";
System.IO.Directory.CreateDirectory(output);
void Require(bool value, string label) { if (!value) throw new Exception(label); results.Add("PASS: " + label); }
void Set(object obj, string field, object value) => obj.GetType().GetField(field, Flags).SetValue(obj, value);
object Get(object obj, string field) => obj.GetType().GetField(field, Flags).GetValue(obj);
object Call(object obj, string method, params object[] args) => obj.GetType().GetMethod(method, Flags).Invoke(obj, args);
var managerFields=new[]{"titleScreenActive","respawning","completed","briefingIntro"};
var managerValues=managerFields.Select(f=>Get(manager,f)).ToArray();
GameObject Make(string name) { var go = new GameObject(name); go.layer = 31; go.transform.position = origin; created.Add(go); return go; }
void Layer(Transform t) { t.gameObject.layer = 31; foreach (Transform child in t) Layer(child); }
try
{
    // AnchorTo normally shakes the live camera. Isolate only this singleton for
    // the duration of the synchronous fixture; restore it even on failure.
    cameraProperty.SetValue(null, null);
    // No frame is yielded: temporarily supply the camera's normal-gameplay
    // guards while keeping the user's menu/intro state intact on return.
    Set(manager,"titleScreenActive",false);Set(manager,"respawning",false);Set(manager,"completed",false);Set(manager,"briefingIntro",null);
    var host = Make("Traversal feedback isolated player");
    var body = host.AddComponent<Rigidbody2D>(); body.simulated = true;
    var capsule = host.AddComponent<CapsuleCollider2D>();
    capsule.size = new Vector2(.72f, 1.75f); capsule.offset = new Vector2(0f, .875f);
    var player = host.AddComponent<MagneticSpearPrototype.MagneticSpearPlayer>();
    var spearHost = Make("Traversal feedback isolated spear");
    var spear = spearHost.AddComponent<MagneticSpearPrototype.MagneticSpearWeapon>();
    player.Initialize(spear); spear.Initialize(player); Layer(host.transform); Layer(spearHost.transform);
    var effects = host.GetComponent<MagneticSpearPrototype.ReviewedPlayerEffects>();
    var traversal = player.Traversal;
    var ghosts = Get(player, "dashAfterimages");
    if (ghosts != null) created.Add((GameObject)Get(ghosts, "root"));
    var surface = Make("Traversal feedback magnetic ceiling");
    surface.transform.position = origin + Vector3.up * 10f;
    surface.AddComponent<BoxCollider2D>().size = new Vector2(10f, 1f);
    surface.AddComponent<MagneticSpearPrototype.GroundSurface2D>();
    surface.AddComponent<MagneticSpearPrototype.MagneticSurface2D>();
    var cameraHost = Make("Traversal feedback isolated camera");
    var camera = cameraHost.AddComponent<Camera>(); camera.enabled = false;
    camera.orthographic = true; camera.orthographicSize = 12.5f; camera.aspect = 16f/9f;
    camera.transform.position = origin + new Vector3(0f, 5f, -10f);
    camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.04f,.06f,.08f);
    camera.allowHDR = camera.allowMSAA = false; camera.cullingMask = 1 << 31;
    var video = cameraHost.AddComponent<MagneticSpearPrototype.FoundryPixelAtmosphere>();
    var existing = UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryPixelAtmosphere>(FindObjectsSortMode.None).First(e => e != video && e.gradeMaterial);
    video.gradeMaterial = existing.gradeMaterial;
    Set(video, "videoPlayer", player); Set(video, "videoSpear", spear); Set(video, "videoBody", body);
    var stateHandler = (Action<MagneticSpearPrototype.SpearState>)Delegate.CreateDelegate(typeof(Action<MagneticSpearPrototype.SpearState>), video,
        video.GetType().GetMethod("OnVideoSpearState", Flags));
    spear.StateChanged += stateHandler;
    var profile = MagneticSpearPrototype.FoundryVideoShaderProfile.Current;
    Require(video.VideoEffectsReady && profile.AttachmentFlash && profile.FlashRadius == 6f && Mathf.Approximately(profile.FlashDuration,.14f),
        "Saved profile enables a supported, bounded six-pixel / 0.14-second attachment flash.");
    var actionShader = Resources.Load<Shader>("Shaders/PlayerActionSurface");
    Require(actionShader && actionShader.isSupported && !UnityEditor.ShaderUtil.ShaderHasError(actionShader), "Action surface shader compiles on the actual GPU.");
    void Advance(float delta) { Call(player,"UpdateReviewedSprites",0f); Call(effects,"Advance",delta); }
    void Reset()
    {
        player.RecoverAt(origin); Set(player,"grounded",false); Set(player,"aimDirection",Vector2.up);
        Set(player,"invulnerabilityTimer",0f); body.position=origin;
        player.DebugSetMove(Vector2.zero,true); Physics2D.SyncTransforms(); Advance(0f);
    }
    void Anchor(bool assisted)
    {
        Require(spear.Throw(Vector2.up,assisted), "Production upward throw accepted (assisted="+assisted+").");
        int steps=0;
        while(spear.State==MagneticSpearPrototype.SpearState.Flying && steps++<160) Call(spear,"TickFlying");
        Require(spear.State==MagneticSpearPrototype.SpearState.Anchored && spear.IsAnchoredTo(surface.GetComponent<Collider2D>()),
            "Production flight collision anchors to the fixture ceiling.");
    }
    void Capture(string name, bool close = false)
    {
        var rt=RenderTexture.GetTemporary(320,180,24,RenderTextureFormat.ARGB32);
        rt.filterMode=FilterMode.Point;
        var previous=RenderTexture.active; var position=camera.transform.position; float size=camera.orthographicSize;
        Texture2D image=null;
        try
        {
            if(close){camera.orthographicSize=2.8f;camera.transform.position=(Vector3)player.CorePosition+new Vector3(0,0,-10);}
            camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;
            image=new Texture2D(320,180,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,320,180),0,0);image.Apply();
            string file=output+"/"+name+".png";System.IO.File.WriteAllBytes(file,image.EncodeToPNG());captures.Add(file);
        }
        finally {camera.targetTexture=null;camera.transform.position=position;camera.orthographicSize=size;RenderTexture.active=previous;
            RenderTexture.ReleaseTemporary(rt);if(image)UnityEngine.Object.DestroyImmediate(image);}
    }
    Reset(); Anchor(true);
    Require(video.AttachmentFlashCount==1 && Vector2.Distance(video.AttachmentFlashWorldPosition,spear.AnchorPosition)<.001f,
        "Exactly one contact flash occurs at the physical anchor, not the aim preview.");
    Advance(.3f);
    Require(effects.TraversalGlowActive && traversal.IsAutoApproaching, "Automatic approach displays the restrained inner rim.");
    Set(video,"impactStartedAt",Time.time-.025f);Capture("01-anchor-success");
    Capture("02-approach-detail",true);
    effects.Hurt();Advance(0f);
    Require(!effects.TraversalGlowActive && (int)Get(effects,"priority")==4, "Damage takes priority over the acceleration rim.");
    int arrivalBefore=effects.TetherArrivalCount;effects.TetherArrival();
    Require(effects.TetherArrivalCount==arrivalBefore && (int)Get(effects,"priority")==4, "Arrival cannot overwrite active damage feedback.");
    Advance(.25f);Require(effects.TraversalGlowActive,"Acceleration rim resumes after damage feedback expires.");
    var renderer=(SpriteRenderer)Get(effects,"target");var before=new MaterialPropertyBlock();renderer.GetPropertyBlock(before);
    Advance(0f);var after=new MaterialPropertyBlock();renderer.GetPropertyBlock(after);
    Require(before.GetVector("_Pulse")==after.GetVector("_Pulse"),"Zero game-time step does not advance the steady rim.");
    int movementSteps=0;
    while(traversal.IsAutoApproaching && movementSteps++<200)
    {
        traversal.BeginPhysicsStep(Vector2.zero,false);traversal.ApplyTether(false,out _);
        body.position+=body.linearVelocity*Time.fixedDeltaTime;host.transform.position=body.position;Physics2D.SyncTransforms();
    }
    Advance(0f);
    Require(traversal.IsActionReady && !traversal.HasRope && spear.State==MagneticSpearPrototype.SpearState.Returning,
        "Production automatic arrival still recalls the spear and grants free movement: state="+spear.State+", ready="+traversal.IsActionReady+", rope="+traversal.HasRope+", steps="+movementSteps+", arrivalCount="+effects.TetherArrivalCount+", gap="+Vector2.Distance(player.CorePosition,spear.AnchorPosition)+", velocity="+body.linearVelocity);
    Require(effects.TetherArrivalCount==arrivalBefore+1 && !effects.TraversalGlowActive,
        "Arrival produces one distinct surface sweep and ends the acceleration rim.");
    Capture("03-arrival-detail",true);
    for(int i=0;i<3;i++)traversal.ApplyTether(false,out _);
    Require(effects.TetherArrivalCount==arrivalBefore+1,"Repeated arrival-window updates do not repeat the success pulse.");
    float frozenAge=(float)Get(effects,"age");Advance(0f);
    Require((float)Get(effects,"age")==frozenAge,"Arrival sweep freezes when game time does not advance.");
    Advance(.2f);Require(effects.ActiveCount==0,"Arrival sweep expires without leaving a persistent glow.");
    Reset();Require(video.AttachmentFlashAge>10f && effects.ActiveCount==0,"Recovery clears both attachment flash and character feedback.");
    Anchor(true);spear.BeginReturn();Advance(.3f);
    Require(!effects.TraversalGlowActive && !traversal.HasRope,"Cancelling approach ends its rim immediately.");
    Reset();Anchor(false);Advance(.3f);
    Require(!effects.TraversalGlowActive,"A manual tether alone is not presented as active acceleration.");
    player.DebugSetPull(true);Call(player,"TryApplyMagneticPull");Advance(0f);
    Require(effects.TraversalGlowActive,"Actual manual Q pull displays the acceleration rim.");
    player.DebugSetPull(false);Call(player,"TryApplyMagneticPull");Advance(0f);
    Require(!effects.TraversalGlowActive,"Releasing Q removes the manual acceleration rim.");
    int manualArrival=effects.TetherArrivalCount;
    body.position += spear.AnchorPosition-player.CorePosition-Vector2.up*.72f;host.transform.position=body.position;Physics2D.SyncTransforms();
    traversal.ApplyTether(false,out _);Advance(0f);
    Require(effects.TetherArrivalCount==manualArrival+1,"Manual tether proximity arrival also emits exactly one sweep.");
    Reset();effects.Impact(player.CorePosition,.7f);float normal=(float)Get(effects,"strength");effects.Clear();
    effects.Impact(player.CorePosition,1f);float heavy=(float)Get(effects,"strength");
    Require(heavy>normal && heavy<=.62f,"Heavy-hit surface feedback is stronger but bounded.");
    effects.Hurt();effects.Impact(player.CorePosition,1f);
    Require((int)Get(effects,"priority")==4,"Heavy-hit feedback cannot overwrite damage feedback.");
    Reset();Anchor(true);Advance(.3f);player.enabled=false;
    Require(!effects.TraversalGlowActive && effects.ActiveCount==0,"Disabling the player clears all traversal feedback.");
    player.enabled=true;player.RecoverAt(origin);
    // Quantify the actual GPU composite at both the default and live sizes.
    Set(video,"impactWorld",(Vector2)(origin+Vector3.up*5f));
    foreach(int width in new[]{320,640})
    {
        int height=width*9/16;
        var source=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32);
        var destination=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32);
        var active=RenderTexture.active;Texture2D baseline=null,flashed=null;
        try
        {
            source.filterMode=FilterMode.Point;destination.filterMode=FilterMode.Point;
            RenderTexture.active=source;GL.Clear(true,true,new Color(.04f,.06f,.08f,1f));
            Texture2D Read()
            {
                RenderTexture.active=destination;var t=new Texture2D(width,height,TextureFormat.RGB24,false);
                t.ReadPixels(new Rect(0,0,width,height),0,0);t.Apply();return t;
            }
            Set(video,"impactStartedAt",-100f);video.RenderVideoLighting(source,destination);baseline=Read();
            Set(video,"impactStartedAt",Time.time-.025f);video.RenderVideoLighting(source,destination);flashed=Read();
            var a=baseline.GetPixels();var b=flashed.GetPixels();int changed=0;float radius=0f;
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                int index=y*width+x;
                if(Mathf.Max(Mathf.Abs(a[index].r-b[index].r),Mathf.Abs(a[index].g-b[index].g),Mathf.Abs(a[index].b-b[index].b))<=.005f)continue;
                changed++;radius=Mathf.Max(radius,Vector2.Distance(new Vector2(x+.5f,y+.5f),new Vector2(width/2+.5f,height/2+.5f)));
            }
            Require(changed>0 && radius<=profile.FlashRadius+.1f,
                "Actual GPU attachment flash is visible and confined to six source pixels at "+width+"x"+height+": changed="+changed+", radius="+radius);
        }
        finally
        {
            RenderTexture.active=active;RenderTexture.ReleaseTemporary(source);RenderTexture.ReleaseTemporary(destination);
            if(baseline)UnityEngine.Object.DestroyImmediate(baseline);if(flashed)UnityEngine.Object.DestroyImmediate(flashed);
        }
    }
    var robotHost=Make("Traversal feedback isolated warning");
    var robot=robotHost.AddComponent<MagneticSpearPrototype.FoundryRobotEnemy>();
    robotHost.GetComponent<Rigidbody2D>().simulated=false;
    var robotProfile=UnityEngine.Object.FindObjectsByType<MagneticSpearPrototype.FoundryRobotEnemy>(FindObjectsSortMode.None).First(r=>r!=robot && r.Profile!=null).Profile;
    Set(robot,"profile",robotProfile);Set(robot,"spawn",new MagneticSpearPrototype.FoundryRobotSpawn{kind=MagneticSpearPrototype.FoundryRobotKind.Gunner});
    Set(robot,"body",robotHost.GetComponent<Rigidbody2D>());Set(robot,"hitbox",robotHost.GetComponent<BoxCollider2D>());
    var warning=robotHost.AddComponent<MagneticSpearPrototype.FoundryRobotTelegraph>();warning.Initialize(2f);Layer(robotHost.transform);
    var core=(LineRenderer)Get(warning,"line");var outline=(LineRenderer)Get(warning,"outline");var halo=(LineRenderer)Get(warning,"glow");
    float initialWidth=0f;
    foreach(float progress in new[]{0f,.6f,.85f,1f})
    {
        Set(robot,"clock",robotProfile.windup*progress);warning.Show(robot,(Vector2)origin+Vector2.right*7f);
        Require(core.enabled && core.startColor.a==1f && outline.enabled && outline.startWidth>core.startWidth && halo.startWidth>outline.startWidth,
            "Warning retains an opaque core, dark outline and separate halo at windup="+progress);
        if(progress==0f)initialWidth=core.startWidth;
        if(progress==.6f)Require(Mathf.Approximately(initialWidth,core.startWidth),"Ordinary windup preserves a stable readable core width.");
    }
    Require(core.startWidth>initialWidth && core.startWidth<=initialWidth*1.161f,"Only the imminent attack gains a bounded width accent.");
    warning.Hide();Require(!core.enabled && !outline.enabled && !halo.enabled,"Cancelling the warning hides every warning layer.");
    Require(video.ActiveTemporaryTextureCount==0,"GPU captures release all temporary bloom textures.");
    System.IO.File.WriteAllLines(output+"/checks.txt",results);
    return new {passed=true,checks=results.Count,results,captures, note="Isolated runtime fixtures; not a full gameplay playthrough."};
}
finally
{
    for(int i=created.Count-1;i>=0;i--)if(created[i])UnityEngine.Object.DestroyImmediate(created[i]);
    foreach(var audio in UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
        if(audio.name.StartsWith("Runtime Tone - ") && Vector3.Distance(audio.transform.position,origin)<30f)UnityEngine.Object.DestroyImmediate(audio.gameObject);
    cameraProperty.SetValue(null,liveCamera);
    for(int i=0;i<managerFields.Length;i++)Set(manager,managerFields[i],managerValues[i]);
    Physics2D.SyncTransforms();
    bool unchanged=scene.isDirty==dirty && scene.rootCount==roots && manager.Player.transform.position==livePosition && manager.Player.Velocity==liveVelocity && Time.timeScale==scale;
    System.IO.File.AppendAllText(output+"/checks.txt","\n"+(unchanged?"PASS":"FAIL")+": Live scene roots, dirty state, player transform/velocity and time scale restored.\n");
    if(!unchanged)throw new Exception("Fixture failed to preserve live scene state.");
}
