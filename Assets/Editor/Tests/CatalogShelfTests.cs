using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Sandplay.UI;

namespace Sandplay.Tests
{
    public class CatalogShelfTests
    {
        [TestCase(126,1)]
        [TestCase(250,2)]
        [TestCase(370,3)]
        [TestCase(650,4)]
        [TestCase(1000,4)]
        public void CatalogColumnsAdaptToPaneWidth(float width,int columns)
        {Assert.AreEqual(columns,CatalogShelfResponsiveLayout.ColumnsForWidth(width));}

        [Test] public void DefaultCatalogWidthHasTwoColumnsAndMinimumHasOne()
        {
            Assert.AreEqual(2,CatalogShelfResponsiveLayout.ColumnsForWidth(CatalogShelfResponsiveLayout.DefaultPaneWidth-14));
            Assert.AreEqual(1,CatalogShelfResponsiveLayout.ColumnsForWidth(CatalogShelfResponsiveLayout.MinimumPaneWidth-14));
            Assert.AreEqual(4,CatalogShelfResponsiveLayout.ColumnsForWidth(CatalogShelfResponsiveLayout.MaximumPaneWidth-14));
            Assert.AreEqual(CatalogShelfResponsiveLayout.MaximumPaneWidth/1200f,
                ResizableReportDock.ClampReportFraction(.99f,1200,CatalogShelfResponsiveLayout.MinimumPaneWidth,CatalogShelfResponsiveLayout.MaximumPaneWidth),.001f);
            Assert.AreEqual(CatalogShelfResponsiveLayout.MinimumPaneWidth/1200f,
                ResizableReportDock.ClampReportFraction(.01f,1200,CatalogShelfResponsiveLayout.MinimumPaneWidth),.001f);
        }

        [Test] public void ResizingShelvesReflowsExistingItemsWithoutReplacingThem()
        {
            var root=new GameObject("CatalogContent",typeof(RectTransform));
            try
            {
                var content=root.GetComponent<RectTransform>();content.sizeDelta=new Vector2(370,500);
                new GameObject("Cat_People",typeof(RectTransform)).transform.SetParent(root.transform,false);
                var items=new RectTransform[6];
                for(int i=0;i<items.Length;i++)
                {
                    items[i]=new GameObject("Item_"+i,typeof(RectTransform)).GetComponent<RectTransform>();
                    items[i].SetParent(root.transform,false);
                }
                var layout=root.AddComponent<CatalogShelfResponsiveLayout>();layout.RefreshLayout();
                Assert.AreEqual(-120,items[5].anchoredPosition.y,.01f);
                content.sizeDelta=new Vector2(250,content.sizeDelta.y);layout.RefreshLayout();
                Assert.AreEqual(-214,items[5].anchoredPosition.y,.01f);
                Assert.AreEqual(322,content.rect.height,.01f);
                content.sizeDelta=new Vector2(650,content.sizeDelta.y);layout.RefreshLayout();
                Assert.AreEqual(-120,items[5].anchoredPosition.y,.01f);
                Assert.AreEqual(228,content.rect.height,.01f);
                for(int i=0;i<items.Length;i++)Assert.AreSame(items[i],root.transform.Find("Item_"+i));
            }
            finally {Object.DestroyImmediate(root);}
        }

        [Test]
        public void ShelfCreatesRendererAndSupportsScrollViewportClipping()
        {
            var shelfObject = new GameObject("DisplayShelf", typeof(RectTransform));
            try
            {
                var shelf = shelfObject.AddComponent<CatalogShelfGraphic>();
                Assert.IsNotNull(shelfObject.GetComponent<CanvasRenderer>());
                Assert.DoesNotThrow(() => shelf.SetClipRect(new Rect(0, 0, 300, 94), true));
                Assert.DoesNotThrow(() => shelf.SetClipRect(Rect.zero, false));
            }
            finally { Object.DestroyImmediate(shelfObject); }
        }

        [TestCase(1f)]
        [TestCase(2.5f)]
        public void PreviewReservesTenScreenPixelsAboveVisibleLabel(float scale)
        {
            var root = new GameObject("CatalogCanvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.scaleFactor = scale;
                var preview = new GameObject("Thumb", typeof(Image)).GetComponent<RectTransform>();
                preview.SetParent(root.transform, false);
                preview.anchorMin = new Vector2(0, 1);
                preview.anchorMax = new Vector2(1, 1);
                preview.pivot = new Vector2(.5f, 0);
                var label = new GameObject("Label", typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
                label.rectTransform.SetParent(root.transform, false);
                label.rectTransform.anchorMin = new Vector2(0, 1);
                label.rectTransform.anchorMax = new Vector2(1, 1);
                label.rectTransform.offsetMin = new Vector2(4, -80);
                label.rectTransform.offsetMax = new Vector2(-4, -57);
                label.alignment = TextAlignmentOptions.Center;
                label.fontSize = 10;
                label.text = "Arch";

                var layout = root.AddComponent<CatalogShelfResponsiveLayout>();
                typeof(CatalogShelfResponsiveLayout).GetMethod("TrackPreview", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(layout, new object[] { preview, label });
                Canvas.ForceUpdateCanvases();
                typeof(CatalogShelfResponsiveLayout).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(layout, null);

                Assert.AreEqual(label.text.Length, label.textInfo.characterCount);
                float glyphTop = float.NegativeInfinity;
                for (int i = 0; i < label.textInfo.characterCount; i++)
                {
                    var character = label.textInfo.characterInfo[i];
                    glyphTop = Mathf.Max(glyphTop,
                        character.baseLine + character.textElement.glyph.metrics.horizontalBearingY * character.scale);
                }
                float labelTop = label.rectTransform.anchoredPosition.y + glyphTop;
                Assert.AreEqual(10f, (preview.offsetMin.y - labelTop) * scale, .01f);
                Assert.AreEqual(-3.2f, preview.offsetMax.y, .01f);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
