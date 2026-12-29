"""Merge OpenTrack position and Phoenix rotation into one OpenTrack UDP stream."""

import math
import select
import socket
import struct


HOST = "127.0.0.1"
POSITION_PORT = 4244  # OpenTrack: X, Y, Z
ROTATION_PORT = 4243  # PhoenixHeadTracker: Yaw, Pitch, Roll
OUTPUT_PORT = 4242    # VRto3D
PACKET = struct.Struct("<6d")  # 48 bytes: X, Y, Z, Yaw, Pitch, Roll


def relay(position_port=POSITION_PORT, rotation_port=ROTATION_PORT,
          output_port=OUTPUT_PORT):
    # Cache the most recent valid sample from each independent source.
    position = None
    rotation = None

    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as pos_sock, \
         socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as rot_sock, \
         socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as out_sock:
        pos_sock.bind((HOST, position_port))
        rot_sock.bind((HOST, rotation_port))
        print(f"Position: {HOST}:{position_port} | Rotation: {HOST}:{rotation_port}")
        print(f"Output: {HOST}:{output_port} | Ctrl+C to stop", flush=True)

        while True:
            # Wait for either source, without requiring synchronized arrivals.
            ready, _, _ = select.select([pos_sock, rot_sock], [], [])
            updated = False

            for sock in ready:
                data, _ = sock.recvfrom(65535)
                if len(data) != PACKET.size:
                    continue

                values = PACKET.unpack(data)
                if not all(math.isfinite(value) for value in values):
                    continue

                if sock is pos_sock:
                    position = values[:3]  # Discard OpenTrack rotation.
                else:
                    rotation = values[3:]  # Discard Phoenix translation.
                updated = True

            # Wait for both initial samples. Afterwards, combine the newest
            # sample with the cached sample from the other source.
            if updated and position is not None and rotation is not None:
                packet = PACKET.pack(*(position + rotation))
                out_sock.sendto(packet, (HOST, output_port))


if __name__ == "__main__":
    try:
        relay()
    except KeyboardInterrupt:
        print("\nStopped.")
