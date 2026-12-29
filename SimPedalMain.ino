
/*
  DIY Sim Racing Pedals - ESP32-C3 SuperMini

  Inputs:
    GPIO 0: Gas Hall sensor
    GPIO 1: Clutch Hall sensor (optional)
    GPIO 3: HX711 DT
    GPIO 4: HX711 SCK

  Outputs:
    GPIO 5: Brake vibration motor
    GPIO 6: Gas vibration motor
    GPIO 7: Clutch vibration motor

  Serial protocol:
    JSON, one message per line, 115200 baud

  Libraries:
    HX711 by bogde
    ArduinoJson by Benoit Blanchon

  ESP32 Arduino Core 3.x
*/

#include <Arduino.h>
#include <HX711.h>
#include <Preferences.h>
#include <ArduinoJson.h>

// ---------------- PIN CONFIGURATION ----------------

const int PIN_GAS       = 0;
const int PIN_CLUTCH    = 1;

const int PIN_HX_DT     = 3;
const int PIN_HX_SCK    = 4;

const int PIN_MOTOR_BRAKE  = 5;
const int PIN_MOTOR_GAS    = 6;
const int PIN_MOTOR_CLUTCH = 7;

// ---------------- PWM CONFIGURATION ----------------

const int PWM_FREQ = 1000;
const int PWM_BITS = 8;
const int PWM_MAX  = 255;

// ---------------- SENSOR CONFIGURATION ----------------

const int ADC_MAX_VALUE = 4095;
const int CLUTCH_PRESENT_THRESHOLD = 100;

const unsigned long TELEMETRY_INTERVAL = 20;
const unsigned long MOTOR_TIMEOUT = 1000;

// HX711 gilt erst als ausgefallen, wenn so lange kein neuer Wert kam
// (bei 10 SPS kommt alle 100 ms ein Wert, bei 80 SPS alle 12,5 ms)
const unsigned long HX711_TIMEOUT = 500;

// ---------------- OBJECTS ----------------

HX711 scale;
Preferences preferences;

// ---------------- CALIBRATION ----------------

struct PedalConfig {
  int gasMin = 0;
  int gasMax = 4095;
  float gasDeadzone = 0.02;
  bool gasInvert = false;

  int clutchMin = 0;
  int clutchMax = 4095;
  float clutchDeadzone = 0.02;
  bool clutchInvert = false;

  long brakeMin = 0;
  long brakeMax = 100000;
  float brakeDeadzone = 0.01;
  bool brakeInvert = false;

  float loadcellCountsPerKg = 1000.0;
};

PedalConfig cfg;

// ---------------- VARIABLES ----------------

int gasRaw = 0;
int clutchRaw = 0;

long brakeRaw = 0;
float brakeKg = 0;

unsigned long lastHxSample = 0;  // 0 = noch nie ein Wert empfangen
float hxRate = 0;                // gemessene Abtastrate in Hz

int gasAxis = 0;
int clutchAxis = 0;
int brakeAxis = 0;

bool clutchPresent = false;
bool clutchCandidate = false;

unsigned long clutchCandidateSince = 0;
unsigned long lastTelemetry = 0;
uint32_t telemetrySequence = 0;
unsigned long lastMotorCommand = 0;

int motorBrake = 0;
int motorGas = 0;
int motorClutch = 0;

String serialLine;

// ---------------- CONFIG STORAGE ----------------

void loadConfig() {
  preferences.begin("sim-pedals", true);

  cfg.gasMin = preferences.getInt("gasMin", 0);
  cfg.gasMax = preferences.getInt("gasMax", 4095);
  cfg.gasDeadzone = preferences.getFloat("gasDZ", 0.02);
  cfg.gasInvert = preferences.getBool("gasInv", false);

  cfg.clutchMin = preferences.getInt("clutchMin", 0);
  cfg.clutchMax = preferences.getInt("clutchMax", 4095);
  cfg.clutchDeadzone = preferences.getFloat("clutchDZ", 0.02);
  cfg.clutchInvert = preferences.getBool("clutchInv", false);

  cfg.brakeMin = preferences.getLong("brakeMin", 0);
  cfg.brakeMax = preferences.getLong("brakeMax", 100000);
  cfg.brakeDeadzone = preferences.getFloat("brakeDZ", 0.01);
  cfg.brakeInvert = preferences.getBool("brakeInv", false);

  cfg.loadcellCountsPerKg =
    preferences.getFloat("lcScale", 1000.0);

  preferences.end();
}

void saveConfig() {
  preferences.begin("sim-pedals", false);

  preferences.putInt("gasMin", cfg.gasMin);
  preferences.putInt("gasMax", cfg.gasMax);
  preferences.putFloat("gasDZ", cfg.gasDeadzone);
  preferences.putBool("gasInv", cfg.gasInvert);

  preferences.putInt("clutchMin", cfg.clutchMin);
  preferences.putInt("clutchMax", cfg.clutchMax);
  preferences.putFloat("clutchDZ", cfg.clutchDeadzone);
  preferences.putBool("clutchInv", cfg.clutchInvert);

  preferences.putLong("brakeMin", cfg.brakeMin);
  preferences.putLong("brakeMax", cfg.brakeMax);
  preferences.putFloat("brakeDZ", cfg.brakeDeadzone);
  preferences.putBool("brakeInv", cfg.brakeInvert);

  preferences.putFloat("lcScale", cfg.loadcellCountsPerKg);

  preferences.end();
}

// ---------------- PEDAL CALCULATION ----------------

int calculateAxis(
  float raw,
  float minValue,
  float maxValue,
  float deadzone,
  bool invert
) {
  if (maxValue == minValue) return 0;

  float value = (raw - minValue) /
                (maxValue - minValue);

  value = constrain(value, 0.0, 1.0);

  if (invert) {
    value = 1.0 - value;
  }

  deadzone = constrain(deadzone, 0.0, 0.5);

  if (value <= deadzone) {
    value = 0;
  } else {
    value = (value - deadzone) / (1.0 - deadzone);
  }

  value = constrain(value, 0.0, 1.0);

  return (int)(value * 1000.0);
}

// ---------------- CLUTCH DETECTION ----------------

void updateClutchDetection() {

  bool detected =
    clutchRaw > CLUTCH_PRESENT_THRESHOLD;

  if (detected != clutchCandidate) {
    clutchCandidate = detected;
    clutchCandidateSince = millis();
  }

  // Avoid detection changes caused by short signal disturbances
  if (millis() - clutchCandidateSince > 300) {
    clutchPresent = clutchCandidate;
  }

  if (!clutchPresent) {
    clutchAxis = 0;
    motorClutch = 0;
  }
}

// ---------------- MOTOR CONTROL ----------------

void updateMotors() {

  // Safety timeout: stop all motors if PC communication stops
  if (millis() - lastMotorCommand > MOTOR_TIMEOUT) {
    motorBrake = 0;
    motorGas = 0;
    motorClutch = 0;
  }

  ledcWrite(PIN_MOTOR_BRAKE,
            constrain(motorBrake, 0, PWM_MAX));

  ledcWrite(PIN_MOTOR_GAS,
            constrain(motorGas, 0, PWM_MAX));

  ledcWrite(PIN_MOTOR_CLUTCH,
            clutchPresent
              ? constrain(motorClutch, 0, PWM_MAX)
              : 0);
}

// ---------------- SERIAL COMMANDS ----------------

void sendConfig() {

  JsonDocument doc;

  doc["type"] = "config";

  doc["gasMin"] = cfg.gasMin;
  doc["gasMax"] = cfg.gasMax;
  doc["gasDeadzone"] = cfg.gasDeadzone;
  doc["gasInvert"] = cfg.gasInvert;

  doc["clutchMin"] = cfg.clutchMin;
  doc["clutchMax"] = cfg.clutchMax;
  doc["clutchDeadzone"] = cfg.clutchDeadzone;
  doc["clutchInvert"] = cfg.clutchInvert;

  doc["brakeMin"] = cfg.brakeMin;
  doc["brakeMax"] = cfg.brakeMax;
  doc["brakeDeadzone"] = cfg.brakeDeadzone;
  doc["brakeInvert"] = cfg.brakeInvert;

  doc["loadcellCountsPerKg"] =
    cfg.loadcellCountsPerKg;

  serializeJson(doc, Serial);
  Serial.println();
}

void processCommand(String input) {

  JsonDocument doc;

  DeserializationError error =
    deserializeJson(doc, input);

  if (error) return;

  const char* command = doc["cmd"] | "";

  // Request current configuration
  if (strcmp(command, "getConfig") == 0) {
    sendConfig();
    return;
  }

  // Update configuration
  if (strcmp(command, "config") == 0) {

    cfg.gasMin = doc["gasMin"] | cfg.gasMin;
    cfg.gasMax = doc["gasMax"] | cfg.gasMax;
    cfg.gasDeadzone =
      doc["gasDeadzone"] | cfg.gasDeadzone;
    cfg.gasInvert =
      doc["gasInvert"] | cfg.gasInvert;

    cfg.clutchMin = doc["clutchMin"] | cfg.clutchMin;
    cfg.clutchMax = doc["clutchMax"] | cfg.clutchMax;
    cfg.clutchDeadzone =
      doc["clutchDeadzone"] | cfg.clutchDeadzone;
    cfg.clutchInvert =
      doc["clutchInvert"] | cfg.clutchInvert;

    cfg.brakeMin = doc["brakeMin"] | cfg.brakeMin;
    cfg.brakeMax = doc["brakeMax"] | cfg.brakeMax;
    cfg.brakeDeadzone =
      doc["brakeDeadzone"] | cfg.brakeDeadzone;
    cfg.brakeInvert =
      doc["brakeInvert"] | cfg.brakeInvert;

    cfg.loadcellCountsPerKg =
      doc["loadcellCountsPerKg"] |
      cfg.loadcellCountsPerKg;

    cfg.gasDeadzone =
      constrain(cfg.gasDeadzone, 0.0f, 0.5f);
    cfg.clutchDeadzone =
      constrain(cfg.clutchDeadzone, 0.0f, 0.5f);
    cfg.brakeDeadzone =
      constrain(cfg.brakeDeadzone, 0.0f, 0.5f);

    saveConfig();

    Serial.println("{\"type\":\"configSaved\"}");
    return;
  }

  // Tare loadcell
  if (strcmp(command, "tare") == 0) {

    // Bei 10 SPS ist selten sofort ein Wert da: kurz warten
    if (scale.wait_ready_timeout(500)) {
      scale.tare(10);
      lastHxSample = millis();  // Tara blockiert, kein Ausfall
      Serial.println("{\"type\":\"tareDone\"}");
    } else {
      Serial.println("{\"type\":\"error\",\"message\":\"HX711 not ready\"}");
    }

    return;
  }

  // Set vibration motors
  if (strcmp(command, "motors") == 0) {

    motorBrake = constrain(
      doc["brake"] | 0, 0, PWM_MAX);

    motorGas = constrain(
      doc["gas"] | 0, 0, PWM_MAX);

    motorClutch = constrain(
      doc["clutch"] | 0, 0, PWM_MAX);

    lastMotorCommand = millis();

    return;
  }

  // Stop all motors
  if (strcmp(command, "stop") == 0) {

    motorBrake = 0;
    motorGas = 0;
    motorClutch = 0;

    lastMotorCommand = millis();
    return;
  }

  if (strcmp(command, "ping") == 0) {
    Serial.println("{\"type\":\"pong\"}");
    return;
  }
}

void readSerialCommands() {

  while (Serial.available()) {

    char c = Serial.read();

    if (c == '\n') {
      processCommand(serialLine);
      serialLine = "";
    }
    else if (c != '\r') {
      if (serialLine.length() < 512) {
        serialLine += c;
      } else {
        serialLine = "";
      }
    }
  }
}

// ---------------- TELEMETRY ----------------

void sendTelemetry() {

  JsonDocument doc;

  doc["type"] = "telemetry";

  // Diagnose: Luecken im Zaehler = verlorene Pakete, "ms" = Sendezeitpunkt
  doc["seq"] = telemetrySequence++;
  doc["ms"] = millis();

  doc["gasRaw"] = gasRaw;
  doc["gasAxis"] = gasAxis;

  doc["clutchRaw"] = clutchRaw;
  doc["clutchPresent"] = clutchPresent;
  doc["clutchAxis"] = clutchAxis;

  doc["brakeRaw"] = brakeRaw;
  doc["brakeKg"] = brakeKg;
  doc["brakeAxis"] = brakeAxis;

  doc["hx711Ready"] =
    lastHxSample != 0 &&
    millis() - lastHxSample < HX711_TIMEOUT;
  doc["hx711Rate"] = (int)(hxRate + 0.5f);

  serializeJson(doc, Serial);
  Serial.println();
}

// ---------------- SETUP ----------------

void setup() {

  Serial.begin(115200);
  Serial.setTimeout(2);

  analogReadResolution(12);

  analogSetPinAttenuation(
    PIN_GAS, ADC_11db);

  analogSetPinAttenuation(
    PIN_CLUTCH, ADC_11db);

  pinMode(PIN_GAS, INPUT);
  pinMode(PIN_CLUTCH, INPUT);

  // PWM outputs
  
  ledcAttach(PIN_MOTOR_BRAKE, PWM_FREQ, PWM_BITS);
  ledcAttach(PIN_MOTOR_GAS, PWM_FREQ, PWM_BITS);
  ledcAttach(PIN_MOTOR_CLUTCH, PWM_FREQ, PWM_BITS);

  ledcWrite(PIN_MOTOR_BRAKE, 0);
  ledcWrite(PIN_MOTOR_GAS, 0);
  ledcWrite(PIN_MOTOR_CLUTCH, 0);

  // Load saved settings
  loadConfig();

  // Loadcell
  scale.begin(PIN_HX_DT, PIN_HX_SCK);

  lastMotorCommand = millis();

  delay(500);

  Serial.println("{\"type\":\"ready\",\"firmware\":\"1.2.0\"}");
}

// ---------------- MAIN LOOP ----------------

void loop() {

  readSerialCommands();

  // Read Hall sensors
  gasRaw = analogRead(PIN_GAS);
  clutchRaw = analogRead(PIN_CLUTCH);

  updateClutchDetection();

  // Calculate pedal axes
  gasAxis = calculateAxis(
    gasRaw,
    cfg.gasMin,
    cfg.gasMax,
    cfg.gasDeadzone,
    cfg.gasInvert
  );

  if (clutchPresent) {
    clutchAxis = calculateAxis(
      clutchRaw,
      cfg.clutchMin,
      cfg.clutchMax,
      cfg.clutchDeadzone,
      cfg.clutchInvert
    );
  } else {
    clutchAxis = 0;
  }

  // Read loadcell
  if (scale.is_ready()) {
    unsigned long now = millis();
    unsigned long interval = now - lastHxSample;
    if (lastHxSample != 0 && interval > 0 && interval < HX711_TIMEOUT) {
      float rate = 1000.0f / interval;
      hxRate = hxRate == 0 ? rate : hxRate * 0.9f + rate * 0.1f;
    }
    lastHxSample = now;

    brakeRaw = scale.get_value(1);

    if (cfg.loadcellCountsPerKg != 0) {
      brakeKg =
        (float)brakeRaw /
        cfg.loadcellCountsPerKg;
    } else {
      brakeKg = 0;
    }

    brakeAxis = calculateAxis(
      brakeRaw,
      cfg.brakeMin,
      cfg.brakeMax,
      cfg.brakeDeadzone,
      cfg.brakeInvert
    );
  }

  // Motor control
  updateMotors();

  // Send telemetry at 50 Hz
  if (millis() - lastTelemetry >= TELEMETRY_INTERVAL) {
    lastTelemetry = millis();
    sendTelemetry();
  }

  delay(2);
}
