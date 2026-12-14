package svc

import (
	"context"
	"testing"
	"time"

	"go.mongodb.org/mongo-driver/event"
)

func TestSlowQueryMonitorFlagsSlowAndUnexpectedFailuresOnly(t *testing.T) {
	type record struct {
		cmd    string
		dur    time.Duration
		failed bool
	}
	var captured []record
	mon := NewSlowQueryMonitor(500*time.Millisecond, func(_ context.Context, cmdName string, dur time.Duration, failed bool, _ string) {
		captured = append(captured, record{cmd: cmdName, dur: dur, failed: failed})
	})

	// Fast query -> ignored
	mon.Succeeded(context.Background(), &event.CommandSucceededEvent{
		CommandFinishedEvent: event.CommandFinishedEvent{CommandName: "find", Duration: 120 * time.Millisecond},
	})
	// Slow query -> captured
	mon.Succeeded(context.Background(), &event.CommandSucceededEvent{
		CommandFinishedEvent: event.CommandFinishedEvent{CommandName: "aggregate", Duration: 620 * time.Millisecond},
	})
	// Expected DuplicateKey error -> ignored
	mon.Failed(context.Background(), &event.CommandFailedEvent{
		CommandFinishedEvent: event.CommandFinishedEvent{CommandName: "insert", Duration: 10 * time.Millisecond},
		Failure:              "E11000 DuplicateKey error",
	})
	// Unexpected network/timeout error -> captured
	mon.Failed(context.Background(), &event.CommandFailedEvent{
		CommandFinishedEvent: event.CommandFinishedEvent{CommandName: "update", Duration: 40 * time.Millisecond},
		Failure:              "socket timeout",
	})

	if len(captured) != 2 {
		t.Fatalf("expected 2 monitor events, got %d (%+v)", len(captured), captured)
	}
	if captured[0].cmd != "aggregate" || captured[0].failed {
		t.Fatalf("unexpected first event: %+v", captured[0])
	}
	if captured[1].cmd != "update" || !captured[1].failed {
		t.Fatalf("unexpected second event: %+v", captured[1])
	}
}

func TestCheckReadinessUninitializedReturnsFalse(t *testing.T) {
	ready, checks := CheckReadiness(context.Background(), nil)
	if ready {
		t.Fatal("expected nil service context to report not ready")
	}
	if checks["mongodb"] != "uninitialized" || checks["redis"] != "uninitialized" {
		t.Fatalf("unexpected checks map: %+v", checks)
	}
}
