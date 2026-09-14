
if (!UnityEditor.EditorApplication.isPlaying) throw new Exception("Run in Play mode.");
if (MagneticSpearPrototype.MagneticGameManager.Instance && MagneticSpearPrototype.MagneticGameManager.Instance.TitleScreenActive)
    throw new Exception("Start gameplay from the title before running animation checks.");
const System.Reflection.BindingFlags Flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var origin = new Vector3(28000,28000,0);
var results = new List<string>();
var captures = new List<string>();
GameObject host = null, spearHost = null, ghostRoot = null;
void Require(bool value, string label) { if (!value) throw new Exception(label); results.Add(label); }
void Set(object obj, string field, object value) => obj.GetType().GetField(field,Flags).SetValue(obj,value);
object Get(object obj, string field) => obj.GetType().GetField(field,Flags).GetValue(obj);
void Call(object obj, string method, params object[] args) => obj.GetType().GetMethod(method,Flags).Invoke(obj,args);
void Layer(Transform t) { t.gameObject.layer=31; foreach(Transform child in t) Layer(child); }
void Capture(string name, Vector3 center)
{
    var cameraHost=new GameObject("Shader effects capture");
    var texture=RenderTexture.GetTemporary(960,640,24);
    Texture2D image=null;var old=RenderTexture.active;
    try
    {
        var camera=cameraHost.AddComponent<Camera>(); camera.enabled=false;
        camera.orthographic=true;camera.orthographicSize=2.4f;
        camera.transform.position=center+new Vector3(0,0,-10);
        camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.065f,.085f,.10f);
        camera.cullingMask=1<<31;camera.targetTexture=texture;camera.allowHDR=false;camera.allowMSAA=false;
        camera.Render();RenderTexture.active=texture;
        image=new Texture2D(960,640,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,960,640),0,0);image.Apply();
        string path="output/PlayerShaderEffects/"+name+".png";
        System.IO.Directory.CreateDirectory("output/PlayerShaderEffects");
        System.IO.File.WriteAllBytes(path,image.EncodeToPNG());captures.Add(path);
    }
    finally {RenderTexture.active=old;RenderTexture.ReleaseTemporary(texture);if(image)UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(cameraHost);}
}
try
{
    foreach(string path in new[]{"Shaders/DashAfterimage","Shaders/PlayerAirAttack","Shaders/PlayerActionSurface"})
    {
        var shader=Resources.Load<Shader>(path);
        Require(shader && shader.isSupported && !UnityEditor.ShaderUtil.ShaderHasError(shader),path+" compiled and included in Resources");
    }
    host=new GameObject("Shader effects isolated player");host.transform.position=origin;
    host.AddComponent<Rigidbody2D>().simulated=false;
    var capsule=host.AddComponent<CapsuleCollider2D>();capsule.size=new Vector2(.72f,1.75f);capsule.offset=new Vector2(0,.875f);
    var player=host.AddComponent<MagneticSpearPrototype.MagneticSpearPlayer>();
    spearHost=new GameObject("Shader effects isolated spear");spearHost.transform.position=origin;
    var spear=spearHost.AddComponent<MagneticSpearPrototype.MagneticSpearWeapon>();player.Initialize(spear);spear.Initialize(player);
    Layer(host.transform);Layer(spearHost.transform);
    var effects=host.GetComponent<MagneticSpearPrototype.ReviewedPlayerEffects>();
    var ghosts=Get(player,"dashAfterimages");
    Require(ghosts!=null,"Afterimage helper is connected to the actual character");
    ghostRoot=(GameObject)Get(ghosts,"root");
    var pool=(SpriteRenderer[])Get(ghosts,"ghosts");
    void Reset(bool grounded,Vector2 direction)
    {
        player.RecoverAt(origin);Set(player,"grounded",grounded);Set(player,"aimDirection",direction);
        Set(player,"facingDirection",direction.x<0?-1f:1f);Set(player,"invulnerabilityTimer",0f);
        Call(player,"UpdateReviewedSprites",0f);
    }
    void Attack(MagneticSpearPrototype.DamageKind kind) => Call(player,"PerformAttack",1f,kind,player.CombatSettings.NormalRadius,0f);
    MeshRenderer Arc() => host.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r=>r.name=="Air attack shader arc");
    Reset(false,Vector2.right);Attack(MagneticSpearPrototype.DamageKind.Melee);
    Call(player,"UpdateReviewedSprites",.03f);Call(player,"UpdateDashAfterimages",.016f);
    Require(Arc() && Arc().enabled,"Accepted air attack starts the shader slash");
    Require(pool.Any(r=>r.enabled),"Air strike captures a pose without needing movement");
    for(int i=0;i<3;i++)
    {
        host.transform.position+=new Vector3(.22f,.06f,0);
        Call(player,"UpdateReviewedSprites",.045f);Call(player,"UpdateDashAfterimages",.045f);Call(effects,"Advance",.035f);
    }
    Require(pool.Count(r=>r.enabled)>=3,"Air strike leaves multiple fading poses");
    Require(Vector2.Distance(Arc().transform.position,player.CorePosition)<.01f,"Slash follows the player core");
    Capture("air_attack_right",origin+new Vector3(.25f,1.1f,0));
    var ghost=pool.First(r=>r.enabled);var ghostPosition=ghost.transform.position;
    var before=new MaterialPropertyBlock();ghost.GetPropertyBlock(before);
    Call(player,"UpdateDashAfterimages",0f);
    var after=new MaterialPropertyBlock();ghost.GetPropertyBlock(after);
    Require(before.GetFloat("_Age")==after.GetFloat("_Age"),"Zero game time freezes afterimage dissolve");
    host.transform.position+=Vector3.right;Call(effects,"Advance",0f);
    Require(ghost.transform.position==ghostPosition,"Old poses remain in world space");
    foreach(var direction in new[]{Vector2.left,Vector2.up,Vector2.down})
    {
        Reset(false,direction);Attack(MagneticSpearPrototype.DamageKind.ChargedMelee);
        Call(player,"UpdateReviewedSprites",.08f);Call(effects,"Advance",.08f);
        Require(Arc().enabled && Vector2.Dot(Arc().transform.right,direction)>.99f,"Air slash aims "+direction);
        Capture(direction==Vector2.left?"air_attack_left":direction==Vector2.up?"air_attack_up":"air_attack_down",origin+Vector3.up*1.1f);
    }
    Reset(true,Vector2.right);Attack(MagneticSpearPrototype.DamageKind.Melee);
    Require(!Arc().enabled,"Ground attack keeps its existing artwork and surface shader");
    Reset(false,Vector2.right);spear.Throw(Vector2.right,false);Attack(MagneticSpearPrototype.DamageKind.Melee);
    Require(!Arc().enabled,"Rejected unarmed attack creates no air slash");
    Reset(false,Vector2.right);Attack(MagneticSpearPrototype.DamageKind.Melee);effects.Dash(1,false);
    Require(!Arc().enabled,"Dash interrupts the airborne slash");
    Reset(false,Vector2.right);Attack(MagneticSpearPrototype.DamageKind.Melee);Set(player,"grounded",true);Call(effects,"Advance",.016f);
    Require(!Arc().enabled,"Landing interrupts the airborne slash");
    Reset(false,Vector2.right);Attack(MagneticSpearPrototype.DamageKind.Melee);effects.Hurt();
    Require(!Arc().enabled,"Damage interrupts the airborne slash");
    Reset(false,Vector2.right);Attack(MagneticSpearPrototype.DamageKind.Melee);Call(effects,"Advance",.3f);
    Require(!Arc().enabled,"Slash expires on game time");
    Reset(true,Vector2.right);player.DebugSetMove(Vector2.right,true);player.DebugStartDash();
    Call(player,"UpdateReviewedSprites",.02f);Call(player,"UpdateDashAfterimages",.016f);
    host.transform.position+=Vector3.right*3.4f;Call(player,"UpdateReviewedSprites",.02f);Call(player,"UpdateDashAfterimages",.05f);
    Require(pool.Count(r=>r.enabled)>=3,"Actual dash emits the original distance-spaced red ghosts: count="+pool.Count(r=>r.enabled)+", clip="+player.ReviewedAnimation+", timer="+Get(player,"dashTimer")+", spacing="+Get(player,"dashAfterimageSpacing"));
    Capture("dash_afterimages",origin+new Vector3(1.6f,1.05f,0));
    player.RecoverAt(origin);
    Require(!pool.Any(r=>r.enabled)&&!Arc().enabled,"Checkpoint recovery clears both effects immediately");
    for(int i=0;i<40;i++){Reset(false,Vector2.right);Attack(MagneticSpearPrototype.DamageKind.Melee);}
    Require(host.GetComponentsInChildren<MeshRenderer>(true).Count(r=>r.name=="Air attack shader arc")==1 && pool.Length==24,
        "Repeated attacks reuse one arc and a bounded 24-pose pool");
    Require(host.GetComponentsInChildren<Collider2D>().Length==1,"Effects create no extra colliders");
    player.enabled=false;Require(!pool.Any(r=>r.enabled)&&!Arc().enabled,"Disabling the character clears both effects");
    System.IO.File.WriteAllLines("output/PlayerShaderEffects/checks.txt",results.Select(s=>"PASS: "+s));
    return new {passed=true,checks=results.Count,results,captures};
}
finally
{
    if(host)UnityEngine.Object.DestroyImmediate(host);
    if(spearHost)UnityEngine.Object.DestroyImmediate(spearHost);
    if(ghostRoot)UnityEngine.Object.DestroyImmediate(ghostRoot);
    foreach(var audio in UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
        if(audio.name.StartsWith("Runtime Tone - ") && Vector3.Distance(audio.transform.position,origin)<20)UnityEngine.Object.DestroyImmediate(audio.gameObject);
}
