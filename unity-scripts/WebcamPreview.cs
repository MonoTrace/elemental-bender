using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using TMPro;

public class WebcamPreview : MonoBehaviour {
    public string frameUrl = "http://127.0.0.1:5056/frame.jpg";
    [Tooltip("Preview poll rate. The webcam delivers at most 30 fps.")]
    public float maxFps = 30;
    public bool PreviewVisible { get; private set; } = true;
    public bool HasFrame { get; private set; }
    public int ReceivedFrames { get; private set; }
    GameObject panel;
    UnityEngine.UI.RawImage image;
    TMP_Text caption, buttonLabel;
    Texture2D texture;

    UnityEngine.UI.Image linkDot;
    string link="";

    public void Build(Transform canvas) {
        // Bottom-right camera card in the HUD's style: slate glass, ivory caption, a status dot.
        var background=BattlePresentation.Panel(canvas,"WebcamPanel",new Vector2(1,0),new Vector2(-24,24),new Vector2(272,192),BattlePresentation.PanelColor);
        background.sprite=ElementalFx.Rounded; background.type=UnityEngine.UI.Image.Type.Sliced;
        panel=background.gameObject;
        var viewport=new GameObject("FrameViewport",typeof(RectTransform),typeof(UnityEngine.UI.RectMask2D));viewport.transform.SetParent(panel.transform,false);
        var bounds=viewport.GetComponent<RectTransform>();bounds.anchorMin=Vector2.zero;bounds.anchorMax=Vector2.one;
        bounds.offsetMin=new Vector2(8,30);bounds.offsetMax=new Vector2(-8,-8);
        var picture=new GameObject("WebcamImage",typeof(RectTransform),typeof(UnityEngine.UI.RawImage),typeof(UnityEngine.UI.AspectRatioFitter));
        picture.transform.SetParent(viewport.transform,false);
        image=picture.GetComponent<UnityEngine.UI.RawImage>();image.raycastTarget=false; image.enabled=false;
        picture.GetComponent<UnityEngine.UI.AspectRatioFitter>().aspectMode=UnityEngine.UI.AspectRatioFitter.AspectMode.FitInParent;
        linkDot=BattlePresentation.Panel(panel.transform,"LinkDot",new Vector2(0,0),new Vector2(14,10),new Vector2(10,10),BattlePresentation.EnemyColor);
        linkDot.sprite=ElementalFx.Circle;
        caption=BattlePresentation.Label(panel.transform,"WebcamStatus",new Vector2(0,0),new Vector2(30,5),new Vector2(180,20),12);
        caption.fontStyle=FontStyles.Bold; caption.characterSpacing=3; caption.color=BattlePresentation.InkDim;
        caption.text="카메라 대기 중";
        var toggle=BattlePresentation.Panel(panel.transform,"WebcamToggle",new Vector2(1,0),new Vector2(-8,5),new Vector2(54,20),new Color(1,1,1,.1f));
        toggle.sprite=ElementalFx.Rounded; toggle.type=UnityEngine.UI.Image.Type.Sliced; toggle.pixelsPerUnitMultiplier=2; toggle.raycastTarget=true;
        var button=toggle.gameObject.AddComponent<UnityEngine.UI.Button>();
        button.targetGraphic=toggle;
        button.onClick.AddListener(TogglePreview);
        buttonLabel=BattlePresentation.Label(toggle.transform,"Label",new Vector2(.5f,.5f),Vector2.zero,new Vector2(54,20),11);
        buttonLabel.fontStyle=FontStyles.Bold; buttonLabel.characterSpacing=2; buttonLabel.color=BattlePresentation.Ink;
        buttonLabel.alignment=TextAlignmentOptions.Center; buttonLabel.text="숨기기";
        StartCoroutine(ReceiveFrames());
    }
    /// <summary>Gesture link state shown on the card (UDP from Python).</summary>
    public void SetLink(bool connected,float transitMs) {
        link=connected?$"  ·  {transitMs:F0}ms":"";
        if(linkDot) linkDot.color=connected?BattlePresentation.PlayerColor:BattlePresentation.EnemyColor;
        if(caption) caption.text=(HasFrame?"실시간":"카메라 대기 중")+link;
    }
    public void TogglePreview() { SetPreviewVisible(!PreviewVisible); }
    public void SetPreviewVisible(bool visible) {
        PreviewVisible=visible;
        if(image) image.transform.parent.gameObject.SetActive(visible);
        var r=panel?panel.GetComponent<RectTransform>():null;
        if(r) r.sizeDelta=new Vector2(272,visible?192:30);
        if(buttonLabel) buttonLabel.text=visible?"숨기기":"보기";
    }
    IEnumerator ReceiveFrames() {
        while(true) {
            if(!PreviewVisible) {yield return new WaitForSecondsRealtime(.2f);continue;}
            float requestStart=Time.realtimeSinceStartup;
            using(var request=UnityWebRequest.Get(frameUrl)) {
                request.timeout=2;
                yield return request.SendWebRequest();
                if(!PreviewVisible) continue;
                if(request.result==UnityWebRequest.Result.Success && request.downloadHandler.data.Length<=1024*1024) {
                    if(!texture) texture=new Texture2D(2,2,TextureFormat.RGB24,false);
                    if(texture.LoadImage(request.downloadHandler.data)) {
                        image.texture=texture;image.enabled=true;
                        image.GetComponent<UnityEngine.UI.AspectRatioFitter>().aspectRatio=(float)texture.width/texture.height;
                        HasFrame=true;ReceivedFrames++;caption.text="실시간"+link;
                    }
                } else {
                    image.enabled=false;HasFrame=false;caption.text="카메라 대기 중"+link;
                }
            }
            // Poll at the camera's rate; subtract the request time so the loop stays near maxFps.
            float wait=1f/maxFps-(Time.realtimeSinceStartup-requestStart);
            if(wait>0) yield return new WaitForSecondsRealtime(wait); else yield return null;
        }
    }
    void OnDestroy() { if(texture) Destroy(texture); }
}
