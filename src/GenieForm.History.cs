using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace TileMosaic
{
    public sealed partial class GenieForm
    {
        sealed class EditState
        {
            public Project Project;
            public FreeTileLayout InactiveLayout;
            public Point? Selection;
            public Photo[] Order;
            public int[] Turns;
            public int PhotoIndex;
            public bool Numbers;
        }

        readonly List<EditState> undo = new List<EditState>();
        readonly List<EditState> redo = new List<EditState>();

        IEnumerable<Photo> ReferencedPhotos()
        {
            return photos.Concat(undo.Concat(redo).SelectMany(s => s.Order)).Distinct();
        }

        EditState CaptureState()
        {
            SaveCrop();
            settings.Frames = photos.Select(p => p.Crop).ToList();
            return new EditState {
                Project = settings.Copy(), InactiveLayout = canvas.CopyInactiveLayout(),
                Selection = canvas.SelectedTile, Numbers = canvas.Numbers,
                PhotoIndex = selected, Order = photos.ToArray(), Turns = photos.Select(p => p.Turns).ToArray()
            };
        }

        void SaveHistory()
        {
            StopPreview();
            var previous = ReferencedPhotos().ToArray();
            undo.Add(CaptureState());
            if (undo.Count > 40) undo.RemoveAt(0);
            redo.Clear();
            foreach (var unused in previous.Except(ReferencedPhotos())) unused.Dispose();
        }

        void RestoreEdit(bool forward)
        {
            var from = forward ? redo : undo;
            var to = forward ? undo : redo;
            if (busy || from.Count == 0) return;
            StopPreview();
            canvas.CancelGesture();
            to.Add(CaptureState());
            var state = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            settings = state.Project;
            photos.Clear();
            photos.AddRange(state.Order);
            for (int i = 0; i < photos.Count; i++)
            {
                photos[i].Crop = settings.Frames[i];
                photos[i].RotateTo(state.Turns[i]);
            }
            canvas.Restore(settings, state.InactiveLayout, state.Selection, state.Numbers);
            ReloadPhotos(state.PhotoIndex);
            RefreshBindingEditor();
            SetStatus("");
        }
    }
}
