using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AIWars.UI
{
    /// <summary>
    /// Invisible full-screen image at the back of the HUD canvas. Any pointer event that no HUD panel
    /// consumed lands here and is forwarded to the placement input. Routing map clicks through the
    /// EventSystem (instead of polling Mouse.current) keeps real and simulated input on one path.
    /// </summary>
    public class MapPointerCatcher : MonoBehaviour, IPointerClickHandler, IPointerMoveHandler, IPointerExitHandler
    {
        public Action<Vector2, PointerEventData.InputButton> Clicked;
        public Action<Vector2?> Moved;

        public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke(eventData.position, eventData.button);
        public void OnPointerMove(PointerEventData eventData) => Moved?.Invoke(eventData.position);
        public void OnPointerExit(PointerEventData eventData) => Moved?.Invoke(null);
    }
}
