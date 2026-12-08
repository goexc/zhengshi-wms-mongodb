package code

import (
	"strings"
	"sync"
	"testing"
)

func TestMonotonicCodeGenerators(t *testing.T) {
	const workers = 8
	const perWorker = 25

	var wg sync.WaitGroup
	outboundCh := make(chan string, workers*perWorker)
	txCh := make(chan string, workers*perWorker)

	for i := 0; i < workers; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			for j := 0; j < perWorker; j++ {
				outboundCh <- NextOutboundOrderCode()
				txCh <- NextCustomerTransactionCode()
			}
		}()
	}
	wg.Wait()
	close(outboundCh)
	close(txCh)

	seenOut := make(map[string]struct{}, workers*perWorker)
	for c := range outboundCh {
		if !strings.HasPrefix(c, "O-") || len(c) != len("O-20060102-15-04-05-000") {
			t.Fatalf("unexpected outbound code format: %q", c)
		}
		if _, dup := seenOut[c]; dup {
			t.Fatalf("duplicate outbound code: %q", c)
		}
		seenOut[c] = struct{}{}
	}

	seenTx := make(map[string]struct{}, workers*perWorker)
	for c := range txCh {
		if !strings.HasPrefix(c, "CT-") || len(c) != len("CT-2006-01-02-15-04-05-000") {
			t.Fatalf("unexpected transaction code format: %q", c)
		}
		if _, dup := seenTx[c]; dup {
			t.Fatalf("duplicate transaction code: %q", c)
		}
		seenTx[c] = struct{}{}
	}
}
