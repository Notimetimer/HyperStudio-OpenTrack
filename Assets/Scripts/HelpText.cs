using DT.UniStart;
using TMPro;
using UnityEngine;

public class HelpText : CBC {
  void Start() {
    var text = this.GetComponent<TMP_Text>();
    text.text = @"Hold `Tab` to show this help.
Press `Enter` to toggle full screen.
Drag screen using mouse to move it along the sphere.
Scroll or press `PageUp / PageDown` to change the sphere radius.
Hold `Ctrl` and scroll (or press `Ctrl + PageUp / PageDown`) to zoom the view: up = telephoto, down = wide angle.
Press `Backspace` to remove a screen.
Press `Ctrl + R` to reset viewpoint direction, radius and field of view.
Press `Ctrl + Shift + R` to reload the scene.
Hold `Ctrl + Alt` and press `Left / Right` to switch output display.
Press `ESC` to exit.";

    // hold tab to show help text
    this.onUpdate.AddListener(() => {
      text.enabled = Input.GetKey(KeyCode.Tab);
    });
  }
}