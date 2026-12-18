using System;
using UnityEngine;

namespace Sandplay.UI
{
    internal sealed class BoardsPageLayout : MonoBehaviour
    {
        private const float Gap = 10;
        private const float RowHeight = 44;
        private RectTransform _filters, _search, _sort, _create, _list, _title, _settings, _preview;
        private Func<bool> _workspace;
        private bool _lastWorkspace;
        private bool _hasPreview = true;

        internal void Initialize(RectTransform filters, RectTransform search,
            RectTransform sort, RectTransform create, RectTransform list, RectTransform title, RectTransform settings,
            RectTransform preview, Func<bool> workspace)
        {
            _filters = filters;
            _search = search;
            _sort = sort;
            _create = create;
            _list = list;
            _title = title;
            _settings = settings;
            _preview = preview;
            _workspace = workspace;
            OnRectTransformDimensionsChange();
        }

        internal void SetHasPreview(bool value)
        {
            if (_hasPreview == value) return;
            _hasPreview = value;
            OnRectTransformDimensionsChange();
        }

        private void OnEnable() => OnRectTransformDimensionsChange();

        private void LateUpdate()
        {
            if (_workspace != null && _lastWorkspace != _workspace()) OnRectTransformDimensionsChange();
        }

        private void OnRectTransformDimensionsChange()
        {
            // Unity can resize the canvas during teardown, after the account backend has been destroyed.
            if (_list == null || Sandplay.Core.UnityRequestLifetime.IsStopping) return;
            var size = ((RectTransform)transform).rect.size;
            bool workspace = _lastWorkspace = _workspace();
            bool narrow = workspace ? WorkspaceLayout.Compact(size) : size.x < 700;
            bool preview = workspace && _hasPreview && !narrow && size.x >= 850;
            _title.gameObject.SetActive(workspace);
            _settings.gameObject.SetActive(workspace && narrow);
            _preview.gameObject.SetActive(preview);
            float unit = workspace && narrow ? WorkspaceLayout.PhoneUnit(size) : 1;
            WorkspaceLayout.Top(_title, 0, 1, 0, 48 * unit, 0, narrow ? 56 * unit : 185);
            WorkspaceLayout.Top(_settings, 1, 1, 0, 44 * unit, -44 * unit);
            if (workspace)
            {
                float rowHeight = RowHeight * unit;
                float filtersTop = narrow ? 110 * unit : 57;
                float toolbarTop = filtersTop + rowHeight + Gap;
                WorkspaceLayout.Top(_create, narrow ? 0 : 1, 1, narrow ? 54 * unit : 1,
                    46 * unit, narrow ? 0 : -170);
                WorkspaceLayout.Top(_filters, 0, 1, filtersTop, rowHeight);
                float sortStart = narrow ? .58f : .78f;
                Place(_search, 0, sortStart, toolbarTop, rowHeight);
                Place(_sort, sortStart, 1, toolbarTop, rowHeight);
                float listTop = toolbarTop + rowHeight + Gap;
                WorkspaceLayout.Body(_list, 0, preview ? .64f : 1, listTop);
                WorkspaceLayout.Body(_preview, .64f, 1, listTop, 0, 12);
                return;
            }
            WorkspaceLayout.Top(_filters, 0, 1, 0, 36);
            const float legacyToolbarTop = 46;
            float actionsTop = narrow ? legacyToolbarTop + RowHeight + Gap : legacyToolbarTop;
            Place(_search, 0, narrow ? 1f : .65f, legacyToolbarTop, RowHeight);
            Place(_sort, narrow ? 0 : .65f, narrow ? .5f : .83f, actionsTop, RowHeight);
            Place(_create, narrow ? .5f : .83f, 1, actionsTop, RowHeight);
            WorkspaceLayout.Body(_list, 0, 1, actionsTop + RowHeight + Gap);
        }

        private static void Place(RectTransform control, float left, float right, float top, float height)
        {
            WorkspaceLayout.Top(control, left, right, top, height, left == 0 ? 0 : Gap * .5f, right == 1 ? 0 : Gap * .5f);
        }
    }
}
