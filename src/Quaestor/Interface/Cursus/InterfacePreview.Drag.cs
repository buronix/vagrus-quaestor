using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private const int RouteRowHeight = 52;
    private RectTransform routeContent, dragLine;
    private ScrollRect routeScroll;
    private int dragFrom = -1;
    private int dropDestination = -1;
    private Vector2 dragPointer;

    /**
        <summary>Handles drag and drop for a Cursus row, including the movable comitatus marker.</summary>
    */
    private void AddRouteDrag(RectTransform row, int index)
    {
        var trigger = row.gameObject.AddComponent<EventTrigger>();
        AddPointerEvent(trigger, EventTriggerType.Scroll, routeScroll.OnScroll);
        AddPointerEvent(trigger, EventTriggerType.BeginDrag, data =>
        {
            if (data.button != PointerEventData.InputButton.Left) return;
            dragFrom = index;
            SetVisible(routeRows[index].DragOutline, true);
            dragPointer = data.position;
            UpdateRouteDrag();
        });
        AddPointerEvent(trigger, EventTriggerType.Drag, data =>
        {
            if (data.button == PointerEventData.InputButton.Left && dragFrom == index) dragPointer = data.position;
        });
        AddPointerEvent(trigger, EventTriggerType.EndDrag, data =>
        {
            if (data.button != PointerEventData.InputButton.Left || dragFrom != index) return;
            dragPointer = data.position;
            UpdateDropPosition();
            int destination = dropDestination;
            CancelRouteDrag();
            if (destination >= 0) MoveStop(index, destination);
        });
    }

    private static void AddPointerEvent(EventTrigger trigger, EventTriggerType id, Action<PointerEventData> callback)
    {
        var entry = new EventTrigger.Entry { eventID = id };
        entry.callback.AddListener((UnityAction<BaseEventData>)(data =>
        {
            var pointer = data.TryCast<PointerEventData>();
            if (pointer != null) callback(pointer);
        }));
        trigger.triggers.Add(entry);
    }

    /**
        <summary>Scrolls the route viewport during an active drag and updates the insertion indicator.</summary>
    */
    private void UpdateRouteDrag()
    {
        if (dragFrom < 0 || !cursusOpen || quaestoriumOpen) return;
        var viewport = routeScroll.viewport;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, dragPointer, null, out var local) &&
            local.x >= viewport.rect.xMin && local.x <= viewport.rect.xMax)
        {
            float direction = local.y > viewport.rect.yMax - 30 ? 1 :
                local.y < viewport.rect.yMin + 30 ? -1 : 0;
            if (direction != 0)
                routeScroll.verticalNormalizedPosition = Mathf.Clamp01(routeScroll.verticalNormalizedPosition +
                    direction * Time.unscaledDeltaTime);
        }
        UpdateDropPosition();
    }

    /**
        <summary>Converts a pointer position into an insertion gap and adjusts for removal of the dragged row.</summary>
    */
    private void UpdateDropPosition()
    {
        dropDestination = -1;
        SetVisible(dragLine, false);
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(routeScroll.viewport, dragPointer, null, out var viewportPoint) &&
            routeScroll.viewport.rect.Contains(viewportPoint) &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(routeContent, dragPointer, null, out var point))
        {
            int gap = Mathf.Clamp(Mathf.RoundToInt((routeContent.rect.yMax - point.y) / RouteRowHeight), 0, route.Count);
            // The pointer selects a gap in the current list. Removing the dragged row shifts gaps below it.
            int destination = gap > dragFrom ? gap - 1 : gap;
            if (destination == dragFrom) return;
            dropDestination = destination;
            float y = -gap * RouteRowHeight;
            Place(dragLine, 0, 1, 1, 1, 0, y - 2, 0, y + 2);
            SetVisible(dragLine, true);
        }
    }

    private void CancelRouteDrag()
    {
        if ((uint)dragFrom < (uint)routeRows.Count) SetVisible(routeRows[dragFrom].DragOutline, false);
        dragFrom = -1;
        dropDestination = -1;
        if (dragLine != null) SetVisible(dragLine, false);
    }
}
