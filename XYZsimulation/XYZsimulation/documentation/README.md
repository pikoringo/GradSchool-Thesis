# XYZsimulation
Combination of facial detection, target area computation, and communication with iRC

## Features
- Uses IntelRealSense d435, OpenCV, and 68 Point Shape Predictor
- Z is constant, only XY of target and angle of end effector will be sent
- Uses CRI Interface to communicate with iRC

## How to Run
1. Ensure you have the shape_predictor_68_face_landmarks.dat (download from https://github.com/italojs/facial-landmarks-recognition/blob/master/shape_predictor_68_face_landmarks.dat)
2. Edit Line 136 to the path to your .dat file
3. Plug in your Intel RealSense d435
4. Open igus Robot Control (v13 being used), go to File > Configure Interfaces > CRI Interface
5. IP address: 127.0.0.1, check "Force IP address"
6. Click Start
7. Execute XYZsimulation