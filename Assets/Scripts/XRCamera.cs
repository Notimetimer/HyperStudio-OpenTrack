using DT.UniStart;
using UnityEngine;

public class XRCamera : CBC {
  void Start() {
    var eb = this.Get<IEventBus>();

    // 从 opentrack 接收头部姿态（默认 127.0.0.1:4242）
    var receiver = OpenTrackReceiver.instance;
    if (receiver == null) {
      receiver = gameObject.AddComponent<OpenTrackReceiver>();
    }

    var initPosition = this.transform.position;
    var positionOffset = Vector3.zero;
    var rotationOffset = Quaternion.identity;

    this.onUpdate.AddListener(() => {
      // 用 opentrack 的姿态更新相机位置与旋转
      var position = Vector3.zero;
      var rotation = Quaternion.identity;
      var hasPose = receiver != null && receiver.TryGetPose(out position, out rotation);

      if (hasPose) {
        this.transform.rotation = Quaternion.Inverse(rotationOffset) * rotation;
        this.transform.position = position - positionOffset + initPosition;
      }

      // ctrl + R to reset
      if (Input.GetKey(KeyCode.LeftControl) && Input.GetKeyDown(KeyCode.R)) {
        positionOffset = this.transform.position - initPosition;
        rotationOffset = rotation;
        eb.Invoke("tip", "Reset View");
      }
    });
  }
}
