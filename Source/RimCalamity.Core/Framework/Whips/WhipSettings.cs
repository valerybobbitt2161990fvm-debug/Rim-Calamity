using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimCalamity.Framework.Whips
{
    public class WhipSettings : DefModExtension
    {
        public ThingDef swingDef;
        public RimWorld.StatDef damageFactorStat;
        public RimWorld.StatDef rangeFactorStat, speedFactorStat;
        public int segmentStyle;
        public float segmentSpacing = .32f;
        public DamageDef damageDef;
        public int swingTicks = 38;
        public float sweepAngle = 108f;
        public float hitRadius = .40f;
        public float secondaryDamageFactor = .65f;
        public float windupEnd = .16f;
        public float crackTime = .48f;
        public float recoilStart = .74f;
        public float gripForward = .12f;
        public float gripSide = .10f;
        public float handleLength = .42f;
        public string handleTexPath;
        public float handleWidth = .15f;
        // UV bounds include the generated sprite's alpha silhouette; no image resampling needed.
        public Vector2 handleUvMin = Vector2.zero;
        public Vector2 handleUvMax = Vector2.one;
        public GraphicData heldGraphic;
        public float handPullback = .08f;
        public float handThrust = .04f;
        public float trailOpacity = .10f;
        public List<WhipPoseKey> motionCurve;
        public int impactFlashTicks = 4;
        public bool meleeBodyLunge;
        public SoundDef releaseSound;
        public SoundDef hitSound;
        public float cordWidth = .10f;
        public int thornEvery = 4;
        public Color cordColor = new(.34f,.48f,.12f);
        public Color outlineColor = new(.13f,.19f,.07f);
        public Color accentColor = new(.60f,.69f,.26f);

        public override IEnumerable<string> ConfigErrors()
        {
            if (swingDef == null || !typeof(WhipSwing).IsAssignableFrom(swingDef.thingClass)) yield return "Whip requires a WhipSwing thing definition.";
            if (swingTicks < 12) yield return "Whip swingTicks must be at least 12.";
            if (!(0f < windupEnd && windupEnd < crackTime && crackTime < recoilStart && recoilStart < 1f)) yield return "Whip phases must satisfy 0 < windupEnd < crackTime < recoilStart < 1.";
            if (motionCurve != null)
            {
                if (motionCurve.Count < 2 || motionCurve[0].time != 0f || motionCurve[motionCurve.Count-1].time != 1f)
                    yield return "Whip motion curve must contain at least two keys spanning 0 to 1.";
                for (int i=0;i<motionCurve.Count;i++)
                {
                    var key=motionCurve[i];
                    if (float.IsNaN(key.time) || float.IsInfinity(key.time) || key.time < 0f || key.time > 1f ||
                        float.IsNaN(key.extension) || key.extension < 0f || key.extension > 1f ||
                        float.IsNaN(key.gripAngle) || float.IsInfinity(key.gripAngle) ||
                        float.IsNaN(key.tipBend) || float.IsInfinity(key.tipBend) ||
                        (i>0 && key.time <= motionCurve[i-1].time)) yield return "Invalid whip motion key " + i;
                }
            }
            if (hitRadius <= 0 || handleLength <= 0 || cordWidth <= 0 || secondaryDamageFactor < 0) yield return "Invalid whip dimensions/damage factor.";
        }
    }

    // A projected uncoiling pose: extension controls how much cord has left the grip.
    // The remaining cord stays gathered at the hand instead of forming a full-size orbit.
    public class WhipPoseKey
    {
        public float time;
        public float extension;
        public float gripAngle;
        public float tipBend;
        public float Value(int component) => component == 0 ? extension : component == 1 ? gripAngle : tipBend;
    }

    public static class WhipMotion
    {
        public const int Segments = 40;
        private static readonly WhipPoseKey[] DefaultCurve =
        {
            new() { time=0f, extension=.025f, gripAngle=-115f, tipBend=-50f },
            new() { time=.16f, extension=.20f, gripAngle=-65f, tipBend=-120f },
            new() { time=.32f, extension=.65f, gripAngle=-12f, tipBend=-105f },
            new() { time=.48f, extension=1f, gripAngle=0f, tipBend=0f },
            new() { time=.60f, extension=.83f, gripAngle=42f, tipBend=38f },
            new() { time=.74f, extension=.32f, gripAngle=78f, tipBend=70f },
            new() { time=.88f, extension=.055f, gripAngle=105f, tipBend=80f },
            new() { time=1f, extension=.025f, gripAngle=25f, tipBend=0f }
        };

        static float Ease(float p) { p=Mathf.Clamp01(p);return p*p*(3f-2f*p); }
        // Monotone cubic slopes: continuous velocity without overshooting maximum reach.
        static float Slope(IReadOnlyList<WhipPoseKey> keys,int i,int component)
        {
            if(i==0 || i==keys.Count-1)return 0f;
            float a=(keys[i].Value(component)-keys[i-1].Value(component))/(keys[i].time-keys[i-1].time);
            float b=(keys[i+1].Value(component)-keys[i].Value(component))/(keys[i+1].time-keys[i].time);
            return a*b<=0f ? 0f : 2f*a*b/(a+b);
        }
        static float Sample(IReadOnlyList<WhipPoseKey> keys,int i,float p,int component)
        {
            var a=keys[i];var b=keys[i+1];float dt=b.time-a.time;
            float u=Mathf.Clamp01((p-a.time)/dt),u2=u*u,u3=u2*u;
            float av=a.Value(component),bv=b.Value(component);
            return Mathf.Clamp((2*u3-3*u2+1)*av+(u3-2*u2+u)*dt*Slope(keys,i,component)+
                (-2*u3+3*u2)*bv+(u3-u2)*dt*Slope(keys,i+1,component),Mathf.Min(av,bv),Mathf.Max(av,bv));
        }

        public static Vector3 Grip(Vector3 body, Vector3 heading, WhipSettings settings)
        {
            float mirror=heading.x<-.01f ? -1f : 1f;
            Vector3 side=new(heading.z,0,-heading.x);
            return body.Yto0()+heading*settings.gripForward+side*(settings.gripSide*mirror)+Vector3.back*.10f;
        }

        public static Vector3 Build(Vector3 body,Vector3 heading,float reach,float progress,WhipSettings s,Vector3[] points)
        {
            float p=Mathf.Clamp01(progress),mirror=heading.x<-.01f ? -1f : 1f;
            IReadOnlyList<WhipPoseKey> keys=s.motionCurve != null && s.motionCurve.Count>=2 ? s.motionCurve : DefaultCurve;
            int k=0;while(k<keys.Count-2 && p>keys[k+1].time)k++;
            float extension=Sample(keys,k,p,0);
            float gripAngle=Sample(keys,k,p,1)*(s.sweepAngle/108f);
            float tipBend=Sample(keys,k,p,2)*(s.sweepAngle/108f);
            float pull=Ease(p/s.windupEnd);
            float release=Ease((p-s.windupEnd)/(s.crackTime-s.windupEnd));
            float recover=Ease((p-s.crackTime)/(1f-s.crackTime));
            float travel=Mathf.Lerp(Mathf.Lerp(-s.handPullback*pull,s.handThrust,release),0f,recover);
            Vector3 hand=Grip(body,heading,s)+heading*travel;
            points[0]=hand+Quaternion.AngleAxis(gripAngle*mirror,Vector3.up)*heading*s.handleLength;
            float length=Mathf.Max(.25f,reach-s.gripForward-s.gripSide-s.handleLength-s.handThrust)*extension;
            for(int i=1;i<points.Length;i++)
            {
                float t=(i-.5f)/(points.Length-1);
                // The root leads the stroke; curvature accumulates toward the delayed tip.
                float angle=(gripAngle+tipBend*t*t)*mirror;
                points[i]=points[i-1]+Quaternion.AngleAxis(angle,Vector3.up)*heading*(length/(points.Length-1));
            }
            return hand;
        }
    }
}
