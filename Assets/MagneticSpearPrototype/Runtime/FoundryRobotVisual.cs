using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    public sealed class FoundryRobotVisual : MonoBehaviour
    {
        private static readonly Dictionary<string, Sprite[]> Clips = new();
        private SpriteRenderer spriteRenderer;
        private FoundryRobotKind kind;
        private float walkTime;
        private float flash;
        private float guardFlash;
        private float pixelsPerUnit;
        private Material livingMaterial;
        private Sprite[] deathFrames;
        public int CurrentFrame { get; private set; }
        public SpriteRenderer Renderer => spriteRenderer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetClipCache() => Clips.Clear();

        internal static bool HasLiveFrames(Sprite[] frames)
        {
            if (frames == null || frames.Length == 0) return false;
            foreach (var frame in frames)
                if (!frame) return false;
            return true;
        }

        public void Initialize(FoundryRobotKind value, float h)
        {
            kind=value;
            pixelsPerUnit=49f/h;
            spriteRenderer=gameObject.AddComponent<SpriteRenderer>();
            livingMaterial=spriteRenderer.sharedMaterial;
            spriteRenderer.sortingOrder=16;
            spriteRenderer.sprite=Load(value, "walk", pixelsPerUnit)[0];
        }

        public static Sprite[] Load(FoundryRobotKind kind, string motion, float ppu)
        {
            string key=kind+"_"+motion;
            // With domain reload disabled, the dictionary can survive while
            // Unity destroys the runtime sprites when leaving Play mode.
            if (Clips.TryGetValue(key, out var cached) && HasLiveFrames(cached)) return cached;
            var texture=Resources.Load<Texture2D>("FoundryRobots/"+key);
            if (!texture) { Debug.LogError("Missing robot animation: "+key); return new Sprite[1]; }
            var frames=new Sprite[texture.width/64];
            for(int i=0;i<frames.Length;i++)
            {
                frames[i]=Sprite.Create(texture,new Rect(i*64,0,64,64),new Vector2(28f/64,3f/64),ppu);
                frames[i].name=key+"_"+i;
            }
            Clips[key]=frames;
            return frames;
        }

        public void HitFlash() { flash=.12f; guardFlash=0; }
        public void GuardFlash() => guardFlash=.12f;
        public void SetFacing(float facing) { if(spriteRenderer) spriteRenderer.flipX=facing<0; }

        public float DeathHoverOffset => kind==FoundryRobotKind.Flyer ? FoundryRobotDeathAnimation.HoverOffset(pixelsPerUnit) : 0f;

        public void ResetVisual()
        {
            deathFrames=null; flash=guardFlash=walkTime=0;
            transform.localPosition=Vector3.zero;
            spriteRenderer.sharedMaterial=livingMaterial;
            spriteRenderer.color=Color.white;
        }

        public void BeginDeath(float facing)
        {
            deathFrames=FoundryRobotDeathAnimation.Load(kind,pixelsPerUnit);
            spriteRenderer.sharedMaterial=FoundryRobotDeathAnimation.Material;
            flash=guardFlash=0;
            TickDeath(0,facing);
        }

        public void TickDeath(float age,float facing)
        {
            CurrentFrame=FoundryRobotDeathAnimation.FrameAt(age);
            if(deathFrames!=null) spriteRenderer.sprite=deathFrames[CurrentFrame];
            spriteRenderer.flipX=facing<0;
            float alpha=1-Mathf.InverseLerp(FoundryRobotDeathAnimation.FadeStart,FoundryRobotDeathAnimation.Duration,age);
            spriteRenderer.color=new Color(1,1,1,alpha);
        }

        public void Tick(float speed, float facing, FoundryRobotState state, float progress)
        {
            if (!spriteRenderer) return;
            spriteRenderer.flipX=facing<0;
            flash=Mathf.Max(0,flash-Time.deltaTime);
            guardFlash=Mathf.Max(0,guardFlash-Time.deltaTime);
            if (state==FoundryRobotState.Idle)
            {
                var frames=Load(kind,"walk",pixelsPerUnit);
                if (speed>.08f || kind==FoundryRobotKind.Flyer) walkTime+=Time.deltaTime*Mathf.Max(.65f,speed);
                CurrentFrame=speed>.08f || kind==FoundryRobotKind.Flyer ? (int)(walkTime/ .08f)%frames.Length : 0;
                spriteRenderer.sprite=frames[CurrentFrame];
            }
            else
            {
                var frames=Load(kind,"attack",pixelsPerUnit);
                CurrentFrame=state==FoundryRobotState.Windup ? (progress<.65f?0:1) :
                    state==FoundryRobotState.Active ? 2 : 3;
                spriteRenderer.sprite=frames[Mathf.Min(CurrentFrame,frames.Length-1)];
            }
            spriteRenderer.color=flash>0 ? new Color(1.5f,1.5f,1.5f) :
                guardFlash>0 ? new Color(1f,.65f,.18f) :
                state==FoundryRobotState.Windup ? Color.Lerp(Color.white,new Color(1f,.58f,.25f),.4f+.3f*Mathf.Sin(Time.time*22)) : Color.white;
        }
    }
}
