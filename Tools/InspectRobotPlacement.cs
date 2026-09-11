var stage = UnityEngine.Object.FindFirstObjectByType<MagneticSpearPrototype.FoundryStageController>();
var routes = stage.GetComponentsInChildren<MagneticSpearPrototype.FoundryCampaignRoute>(true).Where(r=>r.isActiveAndEnabled).ToArray();
return string.Join("\n",routes.SelectMany(r=>r.sections).Select(s=>
    "Stage "+s.roomNumber+" "+s.title+"; landings="+string.Join(";",s.safeLandings.Select(p=>p.ToString()))+
    "; route="+string.Join(";",s.centerline.Select(p=>p.ToString()))));
