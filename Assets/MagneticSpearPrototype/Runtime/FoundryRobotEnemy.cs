using UnityEngine;

namespace MagneticSpearPrototype
{
    [RequireComponent(typeof(Rigidbody2D), typeof(BoxCollider2D))]
    public sealed class FoundryRobotEnemy : MonoBehaviour, IPrototypeDirectionalDamageable, IPrototypeMagneticTarget
    {
        private const float GroundGravityScale = 4f;
        private FoundryRobotSpawn spawn;
        private FoundryRobotProfile profile;
        private MagneticSpearPlayer player;
        private Collider2D playerCollider;
        private Rigidbody2D body;
        private BoxCollider2D hitbox;
        private BoxCollider2D hurtbox;
        private FoundryRobotVisual visual;
        private FoundryRobotTelegraph telegraph;
        private MagneticSpearWeapon attachedSpear;
        private float height, health, clock, cooldown, facing=-1;
        private float shieldTurnElapsed;
        private Vector2 deathVisualStart, deathVisualEnd;
        private Vector2 lockedTarget, attackOrigin, lockedDirection;
        private bool dealtDamage, sleeping;
        public FoundryRobotKind Kind => spawn.kind;
        public FoundryRobotState State { get; private set; }
        public bool IsAlive => health>0 && gameObject.activeInHierarchy;
        public bool IsDefeated => spawn!=null && health<=0 && State==FoundryRobotState.Dead;
        public Transform AnchorTransform => transform;
        public float Health => health;
        public float Facing => facing;
        public int StageNumber => spawn.stage;
        public Vector2 Center => body.position+hitbox.offset;
        public Vector2 LockedTarget => lockedTarget;
        public FoundryRobotProfile Profile => profile;
        public float AttackSpeed => profile != null ? Mathf.Max(.1f,profile.attackSpeedMultiplier) : 1f;
        public float AttackWindupProgress => profile != null ? Mathf.Clamp01(clock/Mathf.Max(.01f,profile.windup)) : 0f;
        public float HeightUnit => height;
        public Vector2 SpawnPosition => spawn.position;
        public bool IsSleeping => sleeping;
        public FoundryRobotVisual Visual => visual;
        public BoxCollider2D HurtboxCollider => hurtbox;
        private Vector2 PlayerCenter => playerCollider ? (Vector2)playerCollider.bounds.center : (Vector2)player.transform.position;
        private bool BlockedByGameState => !player || player.Health<=0 ||
            (MagneticGameManager.Instance && (MagneticGameManager.Instance.Completed ||
             MagneticGameManager.Instance.TitleScreenActive || MagneticGameManager.Instance.OpeningOverlayActive || MagneticGameManager.Instance.IsRespawning));

        public void Initialize(FoundryRobotSpawn definition, FoundryRobotProfile settings, MagneticSpearPlayer target, float h)
        {
            spawn=definition; profile=settings; player=target; height=Mathf.Max(.5f,h);
            playerCollider=player ? player.GetComponent<Collider2D>() : null;
            body=GetComponent<Rigidbody2D>(); hitbox=GetComponent<BoxCollider2D>();
            body.freezeRotation=true; body.collisionDetectionMode=CollisionDetectionMode2D.Continuous;
            body.interpolation=RigidbodyInterpolation2D.Interpolate;
            hitbox.size=FoundryRobotGeometry.BodySize(Kind,height);
            hitbox.offset=Vector2.up*(hitbox.size.y*.5f);
            var hurtboxObject=new GameObject("Hurtbox - 피격 영역");
            hurtboxObject.transform.SetParent(transform,false);
            hurtbox=hurtboxObject.AddComponent<BoxCollider2D>();
            hurtbox.size=FoundryRobotGeometry.HurtboxSize(Kind,height);
            hurtbox.offset=Vector2.up*hurtbox.size.y*.5f; hurtbox.isTrigger=true;
            // Contact damage is handled by the attack shape, never by body overlap.
            if (playerCollider) Physics2D.IgnoreCollision(hitbox,playerCollider);
            var art=new GameObject("Reviewed robot animation"); art.transform.SetParent(transform,false);
            visual=art.AddComponent<FoundryRobotVisual>(); visual.Initialize(Kind,height);
            telegraph=gameObject.AddComponent<FoundryRobotTelegraph>(); telegraph.Initialize(height);
            ResetRobot();
        }

        public void ResetRobot()
        {
            if (spawn==null) return;
            attachedSpear?.BeginReturn(); attachedSpear=null;
            FoundryRobotProjectile.ClearFor(this);
            gameObject.SetActive(true); health=profile.health; State=FoundryRobotState.Idle;
            clock=0; cooldown=0; dealtDamage=false; sleeping=false; shieldTurnElapsed=0;
            hitbox.enabled=true; hurtbox.enabled=true; visual.ResetVisual();
            if(playerCollider) Physics2D.IgnoreCollision(hitbox,playerCollider);
            body.simulated=true; body.position=spawn.position; transform.position=spawn.position;
            body.linearVelocity=Vector2.zero; body.gravityScale=Kind==FoundryRobotKind.Flyer?0:GroundGravityScale;
            SetFacing(player && player.transform.position.x>spawn.position.x?1:-1);
            telegraph.Hide(); visual.Tick(0,facing,State,0);
        }

        private void Update()
        {
            if (spawn==null) return;
            if (State==FoundryRobotState.Dead) { UpdateDeath(); return; }
            if (!IsAlive) return;
            if (player && State==FoundryRobotState.Idle)
            {
                var delta=PlayerCenter-Center;
                sleeping=Mathf.Abs(delta.x)>14*height || Mathf.Abs(delta.y)>10*height;
                body.simulated=!sleeping;
            }
            if (sleeping || BlockedByGameState) { telegraph.Hide(); return; }
            visual.Tick(Mathf.Abs(body.linearVelocity.x)/height,facing,State,
                State==FoundryRobotState.Windup ? clock/Mathf.Max(.01f,profile.windup) : clock);
            if (State==FoundryRobotState.Windup)
            {
                var target=Kind==FoundryRobotKind.Leaper ? lockedTarget : PlayerCenter;
                telegraph.Show(this,target);
            }
            else if (State!=FoundryRobotState.Active) telegraph.Hide();
        }

        private void FixedUpdate()
        {
            if (spawn==null || !IsAlive || sleeping) return;
            if (BlockedByGameState)
            {
                State=FoundryRobotState.Idle; clock=0; cooldown=0;
                body.gravityScale=Kind==FoundryRobotKind.Flyer?0:GroundGravityScale;
                body.linearVelocity=new Vector2(0,Kind==FoundryRobotKind.Flyer?0:body.linearVelocity.y); return;
            }
            if (Kind!=FoundryRobotKind.Flyer && body.position.y<spawn.position.y-6*height) { ResetRobot(); return; }
            float dt=Time.fixedDeltaTime;
            // Keep attack clocks in their original animation-time units. Only
            // combat is accelerated; walking and death animation use real time.
            float attackDelta=dt*AttackSpeed;
            clock+=attackDelta; cooldown=Mathf.Max(0,cooldown-attackDelta);
            switch(State)
            {
                case FoundryRobotState.Idle: IdleStep(dt); break;
                case FoundryRobotState.Windup:
                    body.linearVelocity=new Vector2(0,Kind==FoundryRobotKind.Flyer?0:body.linearVelocity.y);
                    if (Kind==FoundryRobotKind.Leaper && TryLanding(out var landing)) lockedTarget=landing;
                    if (clock>=profile.windup) BeginActive();
                    break;
                case FoundryRobotState.Active: ActiveStep(); break;
                case FoundryRobotState.Recovery:
                    if (clock>=profile.recovery) { State=FoundryRobotState.Idle; clock=0; }
                    break;
            }
        }

        private void IdleStep(float dt)
        {
            var delta=PlayerCenter-Center;
            bool detected=Mathf.Abs(delta.x)<=profile.detectionH*height &&
                Mathf.Abs(delta.y)<=(Kind==FoundryRobotKind.Flyer?8:4)*height;
            UpdateFacing(delta,detected,dt);
            if (detected && cooldown<=0 && CanStartAttack())
            {
                if (Kind==FoundryRobotKind.Leaper && !TryLanding(out lockedTarget)) return;
                State=FoundryRobotState.Windup; clock=0; dealtDamage=false;
                body.linearVelocity=new Vector2(0,Kind==FoundryRobotKind.Flyer?0:body.linearVelocity.y);
                return;
            }
            float desired=0;
            if (detected && FoundryRobotPhysics.ClearLine(Center,PlayerCenter))
            {
                float stop=Kind==FoundryRobotKind.Gunner?4.5f*height:profile.triggerH*.75f*height;
                if (Mathf.Abs(delta.x)>stop) desired=facing*profile.moveSpeedH*height;
            }
            if ((body.position.x<=spawn.patrolX.x && desired<0) ||
                (body.position.x>=spawn.patrolX.y && desired>0)) desired=0;
            if (Kind==FoundryRobotKind.Shield && delta.x*facing<0) desired=0;
            if (Kind==FoundryRobotKind.Flyer)
            {
                var goal=spawn.position+Vector2.up*(Mathf.Sin(Time.time*2)*.12f*height);
                if (detected && FoundryRobotPhysics.ClearLine(Center,PlayerCenter))
                {
                    goal.x=Mathf.Clamp(PlayerCenter.x-facing*1.2f*height,spawn.patrolX.x,spawn.patrolX.y);
                    // Approach at melee height; the spawn altitude must not keep the robot out of reach.
                    goal.y=PlayerCenter.y+.45f*height-hitbox.offset.y;
                }
                // Flying movement uses world units per second directly: a setting of 4 caps speed at 4.
                float maxMoveSpeed=Mathf.Max(0f,profile.moveSpeedH);
                float followResponse=2f*maxMoveSpeed/(1.65f*height);
                var velocity=Vector2.ClampMagnitude((goal-body.position)*followResponse,maxMoveSpeed);
                if (FoundryRobotPhysics.WorldRay(Center,velocity.normalized,hitbox.size.x*.7f+.15f,out _)) velocity=Vector2.zero;
                body.linearVelocity=velocity;
            }
            else
            {
                if (desired!=0 && !CanWalk(Mathf.Sign(desired))) desired=0;
                body.linearVelocity=new Vector2(Mathf.MoveTowards(body.linearVelocity.x,desired,12*height*dt),body.linearVelocity.y);
            }
        }

        private void SetFacing(float direction)
        {
            facing=direction>=0?1:-1;
            // The guard direction and the visible shield must change together.
            if(visual) visual.SetFacing(facing);
        }

        private void UpdateFacing(Vector2 delta,bool detected,float dt)
        {
            if(!detected || Mathf.Abs(delta.x)<=.15f) { shieldTurnElapsed=0; return; }
            float desired=Mathf.Sign(delta.x);
            if(Kind!=FoundryRobotKind.Shield) { SetFacing(desired); return; }
            if(desired==facing) { shieldTurnElapsed=0; return; }
            shieldTurnElapsed+=dt;
            if(shieldTurnElapsed>=Mathf.Max(.1f,profile.shieldTurnDelay))
            { SetFacing(desired); shieldTurnElapsed=0; }
        }

        public bool CanStartAttack()
        {
            // Respawn grace delays attacks only; detection and pursuit stay responsive.
            var manager=MagneticGameManager.Instance;
            if (manager && manager.Player==player && manager.RobotGraceActive) return false;
            if (!player || !playerCollider || !FoundryRobotPhysics.ClearLine(Center,PlayerCenter)) return false;
            var delta=PlayerCenter-Center;
            if (Kind==FoundryRobotKind.Flyer)
                return delta.magnitude<=profile.triggerH*height && Mathf.Abs(delta.y)<=.9f*height;
            if (Kind==FoundryRobotKind.Gunner)
                return delta.magnitude<=profile.triggerH*height && Mathf.Abs(delta.y)<=2*height;
            if (Kind==FoundryRobotKind.Shield)
                return delta.x*facing>=0 && Mathf.Abs(delta.x)<=profile.triggerH*height && Mathf.Abs(delta.y)<height*.8f;
            if (Kind==FoundryRobotKind.Leaper)
                return Mathf.Abs(delta.x)>=1.5f*height && Mathf.Abs(delta.x)<=profile.triggerH*height &&
                       Mathf.Abs(delta.y)<1.5f*height && Grounded();
            return delta.magnitude<=profile.triggerH*height;
        }

        private bool CanWalk(float direction)
        {
            var front=body.position+new Vector2(direction*(hitbox.size.x*.5f+.15f),.15f);
            return FoundryRobotPhysics.WorldRay(front,Vector2.down,.5f,out var ground) && ground.normal.y>.6f &&
                !FoundryRobotPhysics.WorldRay(Center,Vector2.right*direction,hitbox.size.x*.5f+.2f,out _);
        }

        private bool Grounded() => FoundryRobotPhysics.WorldRay(body.position+Vector2.up*.12f,Vector2.down,.22f,out var hit) && hit.normal.y>.6f;

        private bool TryLanding(out Vector2 landing)
        {
            landing=body.position;
            float x=Mathf.Clamp(player.transform.position.x,Mathf.Max(spawn.patrolX.x,body.position.x-profile.triggerH*height),
                Mathf.Min(spawn.patrolX.y,body.position.x+profile.triggerH*height));
            if (!FoundryRobotPhysics.WorldRay(new Vector2(x,body.position.y+1.5f*height),Vector2.down,3*height,out var hit) || hit.normal.y<.6f) return false;
            landing=hit.point+Vector2.up*.035f;
            return FoundryRobotPhysics.BodyFits(landing,hitbox.size*.95f);
        }

        private void BeginActive()
        {
            State=FoundryRobotState.Active; clock=0; attackOrigin=Center;
            // Tracking stops here. Neither a bullet, a dive nor a leap can home.
            lockedDirection=Kind==FoundryRobotKind.Shield ? Vector2.right*facing : (PlayerCenter-Center).normalized;
            if (lockedDirection.sqrMagnitude<.1f) lockedDirection=Vector2.right*facing;
            SetFacing(lockedDirection.x>=0?1:-1);
            telegraph.Hide();
            switch(Kind)
            {
                case FoundryRobotKind.Flyer:
                    // Stop just beyond the locked target so the recovery leaves a counterattack opportunity.
                    float diveDistance=Mathf.Min(profile.reachH*height,Vector2.Distance(Center,PlayerCenter)+.35f*height);
                    lockedTarget=Center+lockedDirection*diveDistance;
                    body.linearVelocity=lockedDirection*(7.5f*height*AttackSpeed); break;
                case FoundryRobotKind.Gunner:
                    FoundryRobotProjectile.Fire(this,player,Center+lockedDirection*.22f*height,lockedDirection,
                        profile.reachH*height,Mathf.Max(.1f,profile.projectileSpeedH)*height*AttackSpeed,profile.damage); break;
                case FoundryRobotKind.Shield: body.linearVelocity=Vector2.zero; TryMelee(); break;
                case FoundryRobotKind.Leaper:
                    float flight=.7f/AttackSpeed;
                    // Scale gravity with speed squared to preserve the authored
                    // jump arc and landing point while traversing it faster.
                    body.gravityScale=GroundGravityScale*AttackSpeed*AttackSpeed;
                    var delta=lockedTarget-body.position;
                    body.linearVelocity=new Vector2(delta.x/flight,(delta.y-.5f*Physics2D.gravity.y*body.gravityScale*flight*flight)/flight);
                    break;
                case FoundryRobotKind.Reactor:
                    TryRadial(profile.reachH*height);
                    FoundryRobotTelegraph.Burst(Center,profile.reachH*height);
                    Die(false); break;
            }
        }

        private void ActiveStep()
        {
            switch(Kind)
            {
                case FoundryRobotKind.Flyer:
                    // A swept segment catches a player crossed between physics ticks.
                    var next=Center+body.linearVelocity*Time.fixedDeltaTime;
                    var nearest=(Vector2)playerCollider.bounds.ClosestPoint(Center);
                    if (!dealtDamage && DistanceToSegment(nearest,Center,next)<=FoundryRobotGeometry.DiveHalfWidthH*height &&
                        FoundryRobotPhysics.ClearLine(Center,PlayerCenter)) DealDamage();
                    float diveLength=Vector2.Distance(attackOrigin,lockedTarget);
                    if (dealtDamage || clock>=diveLength/(7.5f*height) || Vector2.Distance(Center,attackOrigin)>=diveLength ||
                        FoundryRobotPhysics.WorldRay(Center,lockedDirection,(FoundryRobotGeometry.DiveHalfWidthH+.05f)*height,out _)) Recover();
                    break;
                case FoundryRobotKind.Leaper:
                    if (clock>.15f && Grounded()) { TryMelee(true); Recover(); }
                    else if(clock>1.3f) Recover();
                    break;
                default:
                    if (Kind==FoundryRobotKind.Shield) TryMelee();
                    if(clock>=.16f) Recover();
                    break;
            }
        }

        private void Recover()
        {
            State=FoundryRobotState.Recovery; clock=0; cooldown=profile.cooldown;
            body.gravityScale=Kind==FoundryRobotKind.Flyer?0:GroundGravityScale;
            body.linearVelocity=new Vector2(0,Kind==FoundryRobotKind.Flyer?0:body.linearVelocity.y);
            telegraph.Hide();
        }

        public Bounds DamageBounds(bool landing=false)
        {
            return FoundryRobotGeometry.MeleeBounds(body.position,Center,facing,profile.reachH*height,height,landing);
        }

        private void TryMelee(bool landing=false)
        {
            if (!dealtDamage && playerCollider && DamageBounds(landing).Intersects(playerCollider.bounds) &&
                FoundryRobotPhysics.ClearLine(Center,PlayerCenter)) DealDamage();
        }

        private void TryRadial(float radius)
        {
            if (playerCollider && Vector2.Distance(Center,playerCollider.ClosestPoint(Center))<=radius &&
                FoundryRobotPhysics.ClearLine(Center,PlayerCenter)) DealDamage();
        }

        private void DealDamage()
        {
            dealtDamage=true;
            player.TakeDamage(profile.damage,Center);
        }

        public bool ApplyDamage(float amount, DamageKind kind, Vector2 hitPoint, Vector2 direction)
        {
            return ReceiveDamage(amount,kind,IsFront(hitPoint,direction));
        }

        public bool ApplyDamageFrom(float amount,DamageKind kind,Vector2 hitPoint,Vector2 direction,Vector2 sourcePosition)
        {
            float side=sourcePosition.x-Center.x;
            bool fromFront=Mathf.Abs(side)>.05f*height ? side*facing>0 : IsFront(hitPoint,direction);
            return ReceiveDamage(amount,kind,fromFront);
        }

        private bool ReceiveDamage(float amount,DamageKind kind,bool fromFront)
        {
            if (!IsAlive || amount<=0) return false;
            if (Kind==FoundryRobotKind.Shield && fromFront &&
                kind!=DamageKind.SpearRecall && kind!=DamageKind.MagneticStrike)
            { visual.GuardFlash(); return false; }
            health-=amount; visual.HitFlash();
            if(Kind==FoundryRobotKind.Shield && !fromFront) shieldTurnElapsed=0;
            if (health<=0) Die();
            return true;
        }

        private bool IsFront(Vector2 hitPoint, Vector2 direction)
        {
            // Projectile travel points toward the target; its source is opposite.
            if(Mathf.Abs(direction.x)>.05f) return -direction.x*facing>0;
            float side=hitPoint.x-Center.x;
            return side*facing>0;
        }

        private void Die(bool playDestruction=true)
        {
            if(State==FoundryRobotState.Dead) return;
            health=0; State=FoundryRobotState.Dead; body.linearVelocity=Vector2.zero;
            clock=0; sleeping=false; dealtDamage=true;
            attachedSpear?.BeginReturn(); attachedSpear=null;
            FoundryRobotProjectile.ClearFor(this);
            telegraph.Hide(); hitbox.enabled=false; hurtbox.enabled=false;
            body.simulated=false;
            // An actual reactor detonation already has its own burst. A killed reactor powers down instead.
            if(!playDestruction) { gameObject.SetActive(false); return; }
            transform.position=body.position;
            deathVisualStart=Vector2.down*visual.DeathHoverOffset;
            deathVisualEnd=deathVisualStart;
            if(FoundryRobotPhysics.WorldRay(body.position+Vector2.up*.1f*height,Vector2.down,8*height,out var floor)
                && floor.normal.y>.5f)
                deathVisualEnd=new Vector2(0,floor.point.y+.025f-body.position.y);
            else if(Kind==FoundryRobotKind.Flyer)
                deathVisualEnd+=Vector2.down*.7f*height;
            visual.transform.localPosition=deathVisualStart;
            visual.BeginDeath(facing);
        }

        private void UpdateDeath()
        {
            // Scaled time pauses the entire death sequence during hitstop and pause.
            clock+=Time.deltaTime;
            float fall=Mathf.Clamp01((clock-.15f)/.33f);
            visual.transform.localPosition=Vector2.Lerp(deathVisualStart,deathVisualEnd,fall*fall);
            visual.TickDeath(clock,facing);
            if(clock>=FoundryRobotDeathAnimation.Duration) gameObject.SetActive(false);
        }
        public bool CanAnchor(Vector2 travelDirection, Vector2 hitPoint) => IsAlive &&
            !(Kind==FoundryRobotKind.Shield && IsFront(hitPoint,travelDirection));
        public Vector2 GetAnchorPosition(Vector2 hitPoint) => hitbox.ClosestPoint(hitPoint);
        public void OnSpearAnchored(MagneticSpearWeapon spear) => attachedSpear=spear;
        public void OnSpearReleased(MagneticSpearWeapon spear) { if(attachedSpear==spear) attachedSpear=null; }

        public static float DistanceToSegment(Vector2 p,Vector2 a,Vector2 b)
        {
            var delta=b-a;
            float t=delta.sqrMagnitude<.000001f?0:Mathf.Clamp01(Vector2.Dot(p-a,delta)/delta.sqrMagnitude);
            return Vector2.Distance(p,a+t*delta);
        }

    }
}
