using DT.UniStart;
using UnityEngine;

public class XRCamera : CBC {
  void Start() {
    var eb = this.Get<IEventBus>();

    // 相机视场角由配置文件决定，修改后无需重新打包
    var camera = this.GetComponent<Camera>();
    if (camera != null && Config.instance.CameraFov > 0f) {
      camera.fieldOfView = Config.instance.CameraFov;
    }

    // 从 opentrack 接收头部姿态（默认 127.0.0.1:4242）
    var receiver = OpenTrackReceiver.instance;
    if (receiver == null) {
      receiver = gameObject.AddComponent<OpenTrackReceiver>();
    }

    var rotationOffset = Quaternion.identity;

    this.onUpdate.AddListener(() => {
      // 只用 opentrack 的旋转，忽略位置（不产生任何平动）
      var position = Vector3.zero;
      var rotation = Quaternion.identity;
      var hasPose = receiver != null && receiver.TryGetPose(out position, out rotation);

      if (hasPose) {
        this.transform.rotation = Quaternion.Inverse(rotationOffset) * rotation;
      }

      // ctrl + R to reset
      if (Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.R)) {
        rotationOffset = rotation;
        eb.Invoke("tip", "Reset View");
      }
    });
  }
}
