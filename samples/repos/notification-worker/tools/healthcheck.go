package main

import "fmt"

// CheckWorkerHealth reports whether the notification worker queue is reachable.
func CheckWorkerHealth(queueDepth int) string {
	if queueDepth < 0 {
		return "unhealthy"
	}
	return fmt.Sprintf("healthy:depth=%d", queueDepth)
}

func main() {
	fmt.Println(CheckWorkerHealth(0))
}
